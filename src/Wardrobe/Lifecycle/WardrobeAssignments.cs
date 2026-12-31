using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Gfl2.Destroyer
{
    internal enum EnemyAssignmentMode
    {
        Default = 0,
        Custom = 1,
        Original = 2
    }

    internal enum OwnScavMode
    {
        SyncWithPmc = 0,
        Custom = 1,
        Original = 2
    }

    internal sealed class WardrobeTarget
    {
        internal string Key { get; }
        internal string Name { get; }
        internal string Category { get; }
        internal string SubGroup { get; }
        internal bool IsEnemy { get; }
        internal bool AllowCustomPool { get; }

        internal WardrobeTarget(string key, string name, string category, string subGroup, bool isEnemy, bool allowCustomPool)
        {
            Key = key;
            Name = name;
            Category = category;
            SubGroup = subGroup;
            IsEnemy = isEnemy;
            AllowCustomPool = allowCustomPool;
        }
    }

#pragma warning disable 0649
    internal sealed class EnemyDefaultManifest
    {
        public int version;
        public Dictionary<string, string[]> roles;
        public Dictionary<string, string[]> groupFallbacks;
    }
#pragma warning restore 0649

    // Modular per-slot & per-enemy assignment store with immediate cold-start persistence.
    // - Self Scav (self.scav): integrated under Self with 3 explicit modes:
    //     * SyncWithPmc ($sync_pmc / unset) -> mirrors Player PMC (including Male Commander, 69 dolls, or Original)
    //     * Custom -> Male Commander OR any of the 69 playable dolls
    //     * Original ($original) -> vanilla Tarkov Scav
    // - Escorts (escort.1..4): 2 explicit states (69 Playable Doll / Original). Never Male Commander.
    // - Remote Player: 3 explicit states (Follow Sync / 69 Playable Doll / Original). Never Male Commander.
    // - Enemies (68 WildSpawnType roles organized into 6 nested categories):
    //     * Default ($default / unset) -> curated GFL2 enemy overhaul model/pool from enemy-defaults.json
    //     * Custom (single 69-doll ID for unique bosses/characters; single OR $pool:id1|id2|... for group-spawned roles)
    //     * Original ($original) -> vanilla Tarkov appearance & audio
    // - Enemy models (gfl2.enemy.*) are NEVER cross-assignable in Custom mode.
    internal sealed class WardrobeAssignments
    {
        internal const string Original = "$original";
        internal const string DefaultEnemy = "$default";
        internal const string SyncPmc = "$sync_pmc";
        internal const string PoolPrefix = "$pool:";
        internal const string OwnScav = "self.scav";
        internal const string RemotePlayer = "player.remote";
        internal const int EscortSeats = 4;

        internal static readonly string[] EnemyCategories =
        {
            "Scav 与中立",
            "西方阵营",
            "俄系与雇佣兵",
            "Boss 与护卫",
            "Cultist 与灯塔",
            "疗养院与感染"
        };

        private readonly Dictionary<string, WardrobeTarget> targetsByKey = new Dictionary<string, WardrobeTarget>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> roleKeyIgnoreCase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<WardrobeTarget> ordered = new List<WardrobeTarget>();
        private readonly List<WardrobeTarget> friendlyTargets = new List<WardrobeTarget>();
        private readonly List<WardrobeTarget> enemyTargets = new List<WardrobeTarget>();
        private Dictionary<string, string> rules;
        private readonly Dictionary<string, string[]> enemyRolePools = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string[]> enemyGroupPools = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        private readonly string file;
        private readonly Func<string, bool> installed;
        private readonly Func<string, bool> playableInstalled;
        private readonly Func<string, bool> selfPlayableInstalled;
        private readonly Action changed;
        private readonly Action<string> warn;

        internal IReadOnlyList<WardrobeTarget> Targets { get { return ordered; } }
        internal IReadOnlyList<WardrobeTarget> FriendlyTargets { get { return friendlyTargets; } }
        internal IReadOnlyList<WardrobeTarget> EnemyTargets { get { return enemyTargets; } }
        internal bool HasEnemyDefaults { get { return enemyRolePools.Count != 0 || enemyGroupPools.Count != 0; } }
        internal bool Active { get { return (rules != null && rules.Count != 0) || HasEnemyDefaults; } }
        internal IReadOnlyDictionary<string, string[]> DefaultRolePools { get { return enemyRolePools; } }

        internal WardrobeAssignments(
            string file,
            Func<string, bool> installed,
            Func<string, bool> playableInstalled,
            Action changed,
            Action<string> warn,
            string enemyDefaultsPath = null,
            Func<string, bool> selfPlayableInstalled = null)
        {
            this.file = file;
            this.installed = installed;
            this.playableInstalled = playableInstalled ?? installed;
            this.selfPlayableInstalled = selfPlayableInstalled ?? this.playableInstalled;
            this.changed = changed;
            this.warn = warn;

            // Friendly explicit slots (zero parent inheritance; OwnScav is merged visually under Self)
            AddFriendly(OwnScav, "本人 Scav", "玩家", "个人");
            for (int i = 1; i <= EscortSeats; i++)
                AddFriendly("escort." + i, "外勤 " + i + " 号位", "外勤梯队", "编成席位");
            AddFriendly(RemotePlayer, "真人队友", "联机", "队友同步");

            // Enemy Category 1: Scav 与中立 (9)
            Role("assault", "Scav", "Scav 与中立", "群组散兵", allowPool: true);
            Role("assaultGroup", "Scav", "Scav 与中立", "群组散兵", allowPool: true);
            Role("marksman", "Sniper Scav", "Scav 与中立", "群组散兵", allowPool: true);
            Role("cursedAssault", "Scav (cursed)", "Scav 与中立", "群组散兵", allowPool: true);
            Role("skier", "Skier Bot (event)", "Scav 与中立", "群组散兵", allowPool: true);
            Role("peacemaker", "Peacekeeper Bot (event)", "Scav 与中立", "群组散兵", allowPool: true);
            Role("crazyAssaultEvent", "Weird Scavs", "Scav 与中立", "群组散兵", allowPool: true);
            Role("gifter", "Santa Claus", "Scav 与中立", "独特中立角色", allowPool: false);
            Role("civilian", "Civilian", "Scav 与中立", "独特中立角色", allowPool: false);

            // Enemy Category 2: 西方阵营 (11)
            Role("pmcUSEC", "USEC", "西方阵营", "常规与特种小队", allowPool: true);
            Role("exUsec", "Rogue", "西方阵营", "常规与特种小队", allowPool: true);
            Role("peacefullZryachiyEvent", "Zryachiy", "西方阵营", "常规与特种小队", allowPool: true);
            Role("untar", "UNTAR", "西方阵营", "常规与特种小队", allowPool: true);
            Role("followeruntar", "followeruntar", "西方阵营", "常规与特种小队", allowPool: true);
            Role("blackdiv", "Black Div.", "西方阵营", "常规与特种小队", allowPool: true);
            Role("bossKnight", "Knight", "西方阵营", "具名首领与亲卫", allowPool: false);
            Role("followerBigPipe", "Big Pipe", "西方阵营", "具名首领与亲卫", allowPool: false);
            Role("followerBirdEye", "Birdeye", "西方阵营", "具名首领与亲卫", allowPool: false);
            Role("bossuntarlead", "bossuntarlead", "西方阵营", "具名首领与亲卫", allowPool: false);
            Role("blackdivboss", "The Wedge", "西方阵营", "具名首领与亲卫", allowPool: false);

            // Enemy Category 3: 俄系与雇佣兵 (14)
            Role("pmcBEAR", "BEAR", "俄系与雇佣兵", "常规与雇佣兵", allowPool: true);
            Role("pmcBot", "Raider", "俄系与雇佣兵", "常规与雇佣兵", allowPool: true);
            Role("ruaf", "RUAF", "俄系与雇佣兵", "常规与雇佣兵", allowPool: true);
            Role("rfarmy", "RFARMY", "俄系与雇佣兵", "常规与雇佣兵", allowPool: true);
            Role("arenaFighter", "arenaFighter", "俄系与雇佣兵", "常规与雇佣兵", allowPool: true);
            Role("arenaFighterEvent", "Smuggler", "俄系与雇佣兵", "常规与雇佣兵", allowPool: true);
            Role("bossGluhar", "Glukhar", "俄系与雇佣兵", "具名首领", allowPool: false);
            Role("bossKolontay", "Kollontay", "俄系与雇佣兵", "具名首领", allowPool: false);
            Role("followerGluharAssault", "Glukhar Guard (Assault)", "俄系与雇佣兵", "首领卫队", allowPool: true);
            Role("followerGluharScout", "Glukhar Guard (Scout)", "俄系与雇佣兵", "首领卫队", allowPool: true);
            Role("followerGluharSecurity", "Glukhar Guard (Security)", "俄系与雇佣兵", "首领卫队", allowPool: true);
            Role("followerGluharSnipe", "Glukhar Guard (Sniper)", "俄系与雇佣兵", "首领卫队", allowPool: true);
            Role("followerKolontayAssault", "Kollontay Guard (Assault)", "俄系与雇佣兵", "首领卫队", allowPool: true);
            Role("followerKolontaySecurity", "Kollontay Guard (Security)", "俄系与雇佣兵", "首领卫队", allowPool: true);

            // Enemy Category 4: Boss 与护卫 (16)
            Role("bossTagilla", "Tagilla", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("bossTagillaAgro", "Shadow of Tagilla", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("bossKilla", "Killa", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("bossKillaAgro", "Vengeful Killa", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("bossKojaniy", "Shturman", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("bossPartisan", "Partisan", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("bossBully", "Reshala", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("bossBoar", "Kaban", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("followerBoarClose1", "Basmach", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("followerBoarClose2", "Gus", "Boss 与护卫", "具名首领与亲卫", allowPool: false);
            Role("followerTagilla", "Tagilla Guard", "Boss 与护卫", "帮派与保镖群组", allowPool: true);
            Role("tagillaHelperAgro", "Labyrinth Guard", "Boss 与护卫", "帮派与保镖群组", allowPool: true);
            Role("followerKojaniy", "Shturman Guard", "Boss 与护卫", "帮派与保镖群组", allowPool: true);
            Role("followerBully", "Reshala Guard", "Boss 与护卫", "帮派与保镖群组", allowPool: true);
            Role("followerBoar", "Kaban Guard", "Boss 与护卫", "帮派与保镖群组", allowPool: true);
            Role("bossBoarSniper", "Kaban Guard (Sniper)", "Boss 与护卫", "帮派与保镖群组", allowPool: true);

            // Enemy Category 5: Cultist 与灯塔 (11)
            Role("sectantPriest", "Cultist Priest", "Cultist 与灯塔", "具名仪式首领", allowPool: false);
            Role("sectantPriestEvent", "Cultist Priest", "Cultist 与灯塔", "具名仪式首领", allowPool: false);
            Role("sectantPredvestnik", "Harbinger", "Cultist 与灯塔", "具名仪式首领", allowPool: false);
            Role("sectantPrizrak", "Ghost", "Cultist 与灯塔", "具名仪式首领", allowPool: false);
            Role("sectantOni", "Oni", "Cultist 与灯塔", "具名仪式首领", allowPool: false);
            Role("bossZryachiy", "Zryachiy", "Cultist 与灯塔", "具名仪式首领", allowPool: false);
            Role("sectantWarrior", "Cultist Warrior", "Cultist 与灯塔", "教团随从与幻影", allowPool: true);
            Role("followerZryachiy", "Zryachiy Guard", "Cultist 与灯塔", "教团随从与幻影", allowPool: true);
            Role("ravangeZryachiyEvent", "Vengeful Zryachiy", "Cultist 与灯塔", "教团随从与幻影", allowPool: true);
            Role("spiritWinter", "spiritWinter", "Cultist 与灯塔", "教团随从与幻影", allowPool: true);
            Role("spiritSpring", "spiritSpring", "Cultist 与灯塔", "教团随从与幻影", allowPool: true);

            // Enemy Category 6: 疗养院与感染 (7)
            Role("bossSanitar", "Sanitar", "疗养院与感染", "具名首领", allowPool: false);
            Role("infectedTagilla", "Infected Tagilla", "疗养院与感染", "具名首领", allowPool: false);
            Role("followerSanitar", "Sanitar Guard", "疗养院与感染", "护卫与感染群组", allowPool: true);
            Role("infectedAssault", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);
            Role("infectedPmc", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);
            Role("infectedLaborant", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);
            Role("infectedCivil", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);

            // Alias for EFT's official typo enum spelling WildSpawnType.sectactPriestEvent
            roleKeyIgnoreCase["sectactPriestEvent"] = "role.sectantPriestEvent";

            // Custom faction Prepatcher WildSpawnType enum names & numeric fallback IDs (BlackDiv / RUAF / UNTAR)
            foreach (string bd in new[] { "blackDivLead", "blackDivAssault", "blackDivBreacher", "blackDivSupport", "blackDivMarksman", "blackDivIb", "848420", "848421", "848422", "848423", "848425", "848426" })
                roleKeyIgnoreCase[bd] = "role.blackdiv";
            roleKeyIgnoreCase["bossWedge"] = "role.blackdivboss";
            roleKeyIgnoreCase["848424"] = "role.blackdivboss";

            // Official SPT 5.0 / EFT 1.0 WildSpawnType exact faction aliases
            // (Note: bossScourgeEventLab & followerScourgeEventLab are deliberately NOT hard-mapped until dedicated design/voice assignment.)
            foreach (string bd50 in new[] { "blackDivision", "bossBullyBlackDiv", "followerBullyBlackDiv", "pmcBotBlackDiv", "pmcBotBlackDivSeason", "followerWedgeLab" })
                roleKeyIgnoreCase[bd50] = "role.blackdiv";
            roleKeyIgnoreCase["bossWedgeLab"] = "role.blackdivboss";

            foreach (string rf in new[] { "ruafRifleman", "ruafRiflemanSenior", "ruafAutorifleman", "ruafGrenadier", "ruafMarksman", "ruafMachinegunner", "remnantRifleman", "848400", "848401", "848402", "848403", "848404", "848405", "848406" })
                roleKeyIgnoreCase[rf] = "role.ruaf";
            foreach (string rf50 in new[] { "vsRF", "vsRFSniper", "vsRFFight" })
                roleKeyIgnoreCase[rf50] = "role.ruaf";

            roleKeyIgnoreCase["infectedScreamer"] = "role.infectedAssault";
            roleKeyIgnoreCase["exUsecFree"] = "role.exUsec";
            roleKeyIgnoreCase["assaultTutorial"] = "role.assault";
            roleKeyIgnoreCase["sentry"] = "role.pmcBot";

            roleKeyIgnoreCase["1170"] = "role.followeruntar";
            roleKeyIgnoreCase["1171"] = "role.bossuntarlead";
            roleKeyIgnoreCase["followeruntarmarksman"] = "role.followeruntar";
            roleKeyIgnoreCase["1172"] = "role.followeruntar";
            roleKeyIgnoreCase["bossuntarofficer"] = "role.bossuntarlead";
            roleKeyIgnoreCase["1173"] = "role.bossuntarlead";

            LoadEnemyDefaults(enemyDefaultsPath);
            try { rules = ReadRules(); }
            catch (Exception e)
            {
                rules = new Dictionary<string, string>(StringComparer.Ordinal);
                warn("Wardrobe assignment preferences: " + e.Message);
            }
        }

        private bool IsAllowedPlayableForKey(string key, string modelId)
        {
            if (string.IsNullOrEmpty(modelId)) return false;
            return key == OwnScav ? selfPlayableInstalled(modelId) : playableInstalled(modelId);
        }

        private void AddFriendly(string key, string name, string category, string subGroup)
        {
            var t = new WardrobeTarget(key, name, category, subGroup, isEnemy: false, allowCustomPool: false);
            targetsByKey[key] = t;
            ordered.Add(t);
            friendlyTargets.Add(t);
        }

        private void Role(string role, string name, string category, string subGroup, bool allowPool)
        {
            string key = "role." + role;
            if (targetsByKey.ContainsKey(key)) return;
            var t = new WardrobeTarget(key, name, category, subGroup, isEnemy: true, allowCustomPool: allowPool);
            targetsByKey[key] = t;
            ordered.Add(t);
            enemyTargets.Add(t);
            roleKeyIgnoreCase[role] = key;
        }

        internal WardrobeTarget FindTarget(string key)
        {
            return key != null && targetsByKey.TryGetValue(key, out var t) ? t : null;
        }

        internal string NamedRole(string role)
        {
            if (string.IsNullOrEmpty(role)) return null;
            return roleKeyIgnoreCase.TryGetValue(role, out var key) ? key : null;
        }

        internal bool IsEnemyTarget(string key)
        {
            return key != null && targetsByKey.TryGetValue(key, out var t) && t.IsEnemy;
        }

        private void LoadEnemyDefaults(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                var doc = JsonConvert.DeserializeObject<EnemyDefaultManifest>(File.ReadAllText(path, Encoding.UTF8));
                if (doc?.roles != null)
                {
                    foreach (var kv in doc.roles)
                    {
                        if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                        var valid = kv.Value
                            .Where(v => !string.IsNullOrEmpty(v))
                            .Select(CoerceEnemyMaskedVariant)
                            .Where(v => installed(v))
                            .ToArray();
                        if (valid.Length > 0) enemyRolePools[kv.Key] = valid;
                    }
                }
                if (doc?.groupFallbacks != null)
                {
                    foreach (var kv in doc.groupFallbacks)
                    {
                        if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                        var valid = kv.Value
                            .Where(v => !string.IsNullOrEmpty(v))
                            .Select(CoerceEnemyMaskedVariant)
                            .Where(v => installed(v))
                            .ToArray();
                        if (valid.Length > 0) enemyGroupPools[kv.Key] = valid;
                    }
                }
            }
            catch (Exception e) { warn("Enemy default appearance table: " + e.Message); }
        }

        // Enemy Defy bosses (Alva / Voymastina) always wear their tactical masks on enemy slots!
        internal string CoerceEnemyMaskedVariant(string id)
        {
            if (id == "gfl2.alva.cn29186.base.default")
            {
                const string masked = "gfl2.alva.cn29186.base.masked";
                if (installed(masked)) return masked;
            }
            else if (id == "gfl2.voymastina.cn29186.base.default")
            {
                const string masked = "gfl2.voymastina.cn29186.base.masked";
                if (installed(masked)) return masked;
            }
            return id;
        }

        private Dictionary<string, string> ReadRules()
        {
            if (!File.Exists(file)) return new Dictionary<string, string>(StringComparer.Ordinal);
            var loaded = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(file, Encoding.UTF8));
            if (loaded == null) throw new InvalidDataException("Invalid wardrobe assignment file.");
            return new Dictionary<string, string>(loaded, StringComparer.Ordinal);
        }

        internal string GetRawRule(string key)
        {
            return key != null && rules != null && rules.TryGetValue(key, out var val) ? val : null;
        }

        internal OwnScavMode GetOwnScavMode()
        {
            string raw = GetRawRule(OwnScav);
            if (string.IsNullOrEmpty(raw) || raw == SyncPmc || raw == DefaultEnemy)
                return OwnScavMode.SyncWithPmc;
            if (raw == Original)
                return OwnScavMode.Original;
            var pool = ParseCustomPool(OwnScav, raw);
            return pool.Length > 0 ? OwnScavMode.Custom : OwnScavMode.SyncWithPmc;
        }

        internal EnemyAssignmentMode GetEnemyMode(string key)
        {
            string raw = GetRawRule(key);
            if (string.IsNullOrEmpty(raw) || raw == DefaultEnemy) return EnemyAssignmentMode.Default;
            if (raw == Original) return EnemyAssignmentMode.Original;
            var pool = ParseCustomPool(key, raw);
            return pool.Length > 0 ? EnemyAssignmentMode.Custom : EnemyAssignmentMode.Default;
        }

        internal string[] GetCustomPool(string key)
        {
            return ParseCustomPool(key, GetRawRule(key));
        }

        private string[] ParseCustomPool(string key, string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw == Original || raw == DefaultEnemy || raw == SyncPmc)
                return Array.Empty<string>();
            bool coerceEnemyMask = FindTarget(key)?.IsEnemy == true;
            if (raw.StartsWith(PoolPrefix, StringComparison.Ordinal))
            {
                string body = raw.Substring(PoolPrefix.Length);
                if (body.Length == 0) return Array.Empty<string>();
                var list = new List<string>();
                var parts = body.Split('|');
                for (int i = 0; i < parts.Length; i++)
                {
                    string id = parts[i].Trim();
                    if (coerceEnemyMask) id = CoerceEnemyMaskedVariant(id);
                    if (id.Length > 0 && IsAllowedPlayableForKey(key, id) && !list.Contains(id))
                        list.Add(id);
                }
                return list.ToArray();
            }
            string single = coerceEnemyMask ? CoerceEnemyMaskedVariant(raw) : raw;
            return IsAllowedPlayableForKey(key, single) ? new[] { single } : Array.Empty<string>();
        }

        internal string[] GetDefaultPool(string key)
        {
            if (string.IsNullOrEmpty(key)) return Array.Empty<string>();
            if (key.StartsWith("role.", StringComparison.Ordinal))
            {
                string roleName = key.Substring(5);
                if (enemyRolePools.TryGetValue(roleName, out var rp) && rp != null && rp.Length > 0)
                    return rp;
            }
            if (enemyGroupPools.TryGetValue(key, out var gp) && gp != null && gp.Length > 0)
                return gp;
            return Array.Empty<string>();
        }

        internal string DescribeEnemyDefault(string key, Func<string, WardrobeChoice> findChoice)
        {
            var pool = GetDefaultPool(key);
            if (pool.Length == 0) return "未安装敌方默认包（将保持原版）";
            if (pool.Length == 1)
            {
                var ch = findChoice != null ? findChoice(pool[0]) : null;
                return ch != null ? EnemySurfaceName(ch) : "";
            }
            var first = findChoice != null ? findChoice(pool[0]) : null;
            string head = first != null ? EnemySurfaceName(first) : "少前2";
            return head + " 等 " + pool.Length + " 套";
        }

        // A voice pack can serve several different units. Always resolve the visible identity first.
        internal static bool UseScavRole(WardrobeTarget target)
        {
            switch (target?.Key)
            {
                case "role.assault":
                case "role.assaultGroup":
                case "role.marksman":
                case "role.cursedAssault":
                case "role.skier":
                case "role.peacemaker":
                case "role.crazyAssaultEvent":
                    return true;
                default:
                    return false;
            }
        }

        internal static string EnemySurfaceName(WardrobeChoice choice, WardrobeTarget target = null)
        {
            if (UseScavRole(target)) return target.Name;
            if (choice?.Character == null) return "";
            var skin = choice.Skin?.name;
            if (WardrobeCatalog.IsEnemyChoice(choice) && !string.IsNullOrWhiteSpace(skin))
                return CleanEnemyDisplayName(skin);
            return CleanEnemyDisplayName(choice.Character.name);
        }

        internal static string CleanEnemyDisplayName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw;
            if (s.StartsWith("【敌方】", StringComparison.Ordinal)) s = s.Substring(4);
            int paren = s.IndexOf(" (", StringComparison.Ordinal);
            if (paren > 0) s = s.Substring(0, paren);
            return s.Trim();
        }

        private static int StableSeedHash(string seed)
        {
            if (string.IsNullOrEmpty(seed)) return 0;
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < seed.Length; i++)
                {
                    h ^= seed[i];
                    h *= 16777619u;
                }
                return (int)(h & 0x7fffffff);
            }
        }

        private static string PickStable(string[] pool, string seed)
        {
            if (pool == null || pool.Length == 0) return null;
            if (pool.Length == 1) return pool[0];
            return pool[StableSeedHash(seed) % pool.Length];
        }

        internal bool TryResolveActor(string targetKey, string profileSeed, out string selection)
        {
            selection = null;
            if (string.IsNullOrEmpty(targetKey)) return false;

            var t = FindTarget(targetKey);
            if (t == null)
            {
                if (enemyGroupPools.TryGetValue(targetKey, out var fb) && fb.Length > 0)
                {
                    selection = PickStable(fb, profileSeed);
                    return selection != null;
                }
                return false;
            }

            if (!t.IsEnemy)
            {
                string raw = GetRawRule(targetKey);
                if (string.IsNullOrEmpty(raw) || raw == Original || raw == DefaultEnemy || raw == SyncPmc)
                    return false;
                var pool = ParseCustomPool(targetKey, raw);
                if (pool.Length > 0)
                {
                    selection = pool[0];
                    return true;
                }
                return false;
            }

            string enemyRaw = GetRawRule(targetKey);
            if (enemyRaw == Original)
                return true;

            if (!string.IsNullOrEmpty(enemyRaw) && enemyRaw != DefaultEnemy)
            {
                var customPool = ParseCustomPool(targetKey, enemyRaw);
                if (customPool.Length > 0)
                {
                    selection = CoerceEnemyMaskedVariant(t.AllowCustomPool ? PickStable(customPool, profileSeed) : customPool[0]);
                    return true;
                }
            }

            var defaultPool = GetDefaultPool(targetKey);
            if (defaultPool.Length > 0)
            {
                selection = CoerceEnemyMaskedVariant(PickStable(defaultPool, profileSeed));
                return selection != null;
            }
            return false;
        }

        internal string GetEffectiveForTarget(string key)
        {
            TryResolveActor(key, null, out var selection);
            return selection;
        }

        internal string ResolveRemotePlayer(string syncedSelection, bool showSynced)
        {
            if (string.IsNullOrEmpty(syncedSelection)) return null;
            string raw = GetRawRule(RemotePlayer);
            if (string.IsNullOrEmpty(raw) || raw == DefaultEnemy || raw == SyncPmc)
                return showSynced ? syncedSelection : null;
            if (raw == Original) return null;
            var pool = ParseCustomPool(RemotePlayer, raw);
            return pool.Length > 0 ? pool[0] : null;
        }

        internal void Assign(string key, string modelIdOrNull)
        {
            var t = FindTarget(key);
            if (t == null) throw new ArgumentException("Unknown actor assignment target: " + key);
            if (modelIdOrNull != null && modelIdOrNull != Original && modelIdOrNull != DefaultEnemy && modelIdOrNull != SyncPmc)
            {
                if (t.IsEnemy) modelIdOrNull = CoerceEnemyMaskedVariant(modelIdOrNull);
                if (!IsAllowedPlayableForKey(key, modelIdOrNull))
                    throw new ArgumentException("Selected playable appearance is not allowed or installed: " + modelIdOrNull);
            }
            WriteRule(key, modelIdOrNull);
        }

        internal void AssignPool(string key, IList<string> playableIds)
        {
            var t = FindTarget(key);
            if (t == null || !t.IsEnemy) throw new ArgumentException("Target does not support custom enemy pool.");
            if (playableIds == null || playableIds.Count == 0)
            {
                WriteRule(key, null);
                return;
            }
            var clean = new List<string>(playableIds.Count);
            for (int i = 0; i < playableIds.Count; i++)
            {
                string id = CoerceEnemyMaskedVariant(playableIds[i]);
                if (!string.IsNullOrEmpty(id) && IsAllowedPlayableForKey(key, id) && !clean.Contains(id))
                    clean.Add(id);
            }
            if (clean.Count == 0)
            {
                WriteRule(key, null);
                return;
            }
            if (!t.AllowCustomPool || clean.Count == 1)
                WriteRule(key, clean[0]);
            else
                WriteRule(key, PoolPrefix + string.Join("|", clean));
        }

        internal void SetCategoryEnemiesMode(string category, EnemyAssignmentMode mode)
        {
            string val = mode == EnemyAssignmentMode.Original ? Original : null;
            foreach (var t in enemyTargets)
            {
                if (string.Equals(t.Category, category, StringComparison.Ordinal))
                    WriteRule(t.Key, val);
            }
        }

        internal void SetAllEnemiesMode(EnemyAssignmentMode mode)
        {
            string val = mode == EnemyAssignmentMode.Original ? Original : null;
            foreach (var t in enemyTargets)
                WriteRule(t.Key, val);
        }

        private void WriteRule(string key, string valueOrNull)
        {
            string dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var editLock = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                Dictionary<string, string> next;
                try { next = ReadRules(); }
                catch (Exception e) when (e is JsonException || e is InvalidDataException)
                {
                    var damaged = file + "." + Guid.NewGuid().ToString("N") + ".invalid";
                    File.Copy(file, damaged);
                    warn("Preserved unreadable appearance rules in " + damaged);
                    next = new Dictionary<string, string>(StringComparer.Ordinal);
                }

                next.Remove("ai");
                next.Remove("ally");
                next.Remove("escort");
                next.Remove("enemy");
                next.Remove("enemy.usec");
                next.Remove("enemy.bear");
                next.Remove("enemy.scav");
                next.Remove("enemy.boss");
                next.Remove("enemy.follower");
                next.Remove("enemy.other");

                if (string.IsNullOrEmpty(valueOrNull) || valueOrNull == DefaultEnemy || (key == OwnScav && valueOrNull == SyncPmc))
                    next.Remove(key);
                else
                    next[key] = valueOrNull;

                var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, JsonConvert.SerializeObject(next, Formatting.Indented), new UTF8Encoding(false));
                    if (File.Exists(file)) File.Replace(temp, file, null);
                    else File.Move(temp, file);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
                rules = next;
            }
            changed?.Invoke();
        }
    }
}
