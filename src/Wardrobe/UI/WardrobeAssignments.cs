using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Gfl2.Destroyer;

internal sealed class WardrobeAssignments
{
	internal const string Original = "$original";

	internal const string DefaultEnemy = "$default";

	internal const string SyncPmc = "$sync_pmc";

	internal const string PoolPrefix = "$pool:";

	internal const string OwnScav = "self.scav";

	internal const string RemotePlayer = "player.remote";

	internal const int EscortSeats = 4;

	internal static readonly string[] EnemyCategories = new string[6] { "Scav 与中立", "西方阵营", "俄系与雇佣兵", "Boss 与护卫", "Cultist 与灯塔", "疗养院与感染" };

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

	internal IReadOnlyList<WardrobeTarget> Targets => ordered;

	internal IReadOnlyList<WardrobeTarget> FriendlyTargets => friendlyTargets;

	internal IReadOnlyList<WardrobeTarget> EnemyTargets => enemyTargets;

	internal bool HasEnemyDefaults
	{
		get
		{
			if (enemyRolePools.Count == 0)
			{
				return enemyGroupPools.Count != 0;
			}
			return true;
		}
	}

	internal bool Active
	{
		get
		{
			if (rules == null || rules.Count == 0)
			{
				return HasEnemyDefaults;
			}
			return true;
		}
	}

	internal IReadOnlyDictionary<string, string[]> DefaultRolePools => enemyRolePools;

	internal WardrobeAssignments(string file, Func<string, bool> installed, Func<string, bool> playableInstalled, Action changed, Action<string> warn, string enemyDefaultsPath = null, Func<string, bool> selfPlayableInstalled = null)
	{
		this.file = file;
		this.installed = installed;
		this.playableInstalled = playableInstalled ?? installed;
		this.selfPlayableInstalled = selfPlayableInstalled ?? this.playableInstalled;
		this.changed = changed;
		this.warn = warn;
		AddFriendly("self.scav", "本人 Scav", "玩家", "个人");
		for (int i = 1; i <= 4; i++)
		{
			AddFriendly("escort." + i, "外勤 " + i + " 号位", "外勤梯队", "编成席位");
		}
		AddFriendly("player.remote", "真人队友", "联机", "队友同步");
		Role("assault", "Scav", "Scav 与中立", "群组散兵", allowPool: true);
		Role("assaultGroup", "Scav", "Scav 与中立", "群组散兵", allowPool: true);
		Role("marksman", "Sniper Scav", "Scav 与中立", "群组散兵", allowPool: true);
		Role("cursedAssault", "Scav (cursed)", "Scav 与中立", "群组散兵", allowPool: true);
		Role("skier", "Skier Bot (event)", "Scav 与中立", "群组散兵", allowPool: true);
		Role("peacemaker", "Peacekeeper Bot (event)", "Scav 与中立", "群组散兵", allowPool: true);
		Role("crazyAssaultEvent", "Weird Scavs", "Scav 与中立", "群组散兵", allowPool: true);
		Role("gifter", "Santa Claus", "Scav 与中立", "独特中立角色", allowPool: false);
		Role("civilian", "Civilian", "Scav 与中立", "独特中立角色", allowPool: false);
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
		Role("bossSanitar", "Sanitar", "疗养院与感染", "具名首领", allowPool: false);
		Role("infectedTagilla", "Infected Tagilla", "疗养院与感染", "具名首领", allowPool: false);
		Role("followerSanitar", "Sanitar Guard", "疗养院与感染", "护卫与感染群组", allowPool: true);
		Role("infectedAssault", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);
		Role("infectedPmc", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);
		Role("infectedLaborant", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);
		Role("infectedCivil", "Infected", "疗养院与感染", "护卫与感染群组", allowPool: true);
		roleKeyIgnoreCase["sectactPriestEvent"] = "role.sectantPriestEvent";
		string[] array = new string[12]
		{
			"blackDivLead", "blackDivAssault", "blackDivBreacher", "blackDivSupport", "blackDivMarksman", "blackDivIb", "848420", "848421", "848422", "848423",
			"848425", "848426"
		};
		foreach (string key in array)
		{
			roleKeyIgnoreCase[key] = "role.blackdiv";
		}
		roleKeyIgnoreCase["bossWedge"] = "role.blackdivboss";
		roleKeyIgnoreCase["848424"] = "role.blackdivboss";
		array = new string[14]
		{
			"ruafRifleman", "ruafRiflemanSenior", "ruafAutorifleman", "ruafGrenadier", "ruafMarksman", "ruafMachinegunner", "remnantRifleman", "848400", "848401", "848402",
			"848403", "848404", "848405", "848406"
		};
		foreach (string key2 in array)
		{
			roleKeyIgnoreCase[key2] = "role.ruaf";
		}
		roleKeyIgnoreCase["1170"] = "role.followeruntar";
		roleKeyIgnoreCase["1171"] = "role.bossuntarlead";
		roleKeyIgnoreCase["followeruntarmarksman"] = "role.followeruntar";
		roleKeyIgnoreCase["1172"] = "role.followeruntar";
		roleKeyIgnoreCase["bossuntarofficer"] = "role.bossuntarlead";
		roleKeyIgnoreCase["1173"] = "role.bossuntarlead";
		LoadEnemyDefaults(enemyDefaultsPath);
		try
		{
			rules = ReadRules();
		}
		catch (Exception ex)
		{
			rules = new Dictionary<string, string>(StringComparer.Ordinal);
			warn("Wardrobe assignment preferences: " + ex.Message);
		}
	}

	private bool IsAllowedPlayableForKey(string key, string modelId)
	{
		if (string.IsNullOrEmpty(modelId))
		{
			return false;
		}
		if (!(key == "self.scav"))
		{
			return playableInstalled(modelId);
		}
		return selfPlayableInstalled(modelId);
	}

	private void AddFriendly(string key, string name, string category, string subGroup)
	{
		WardrobeTarget wardrobeTarget = new WardrobeTarget(key, name, category, subGroup, isEnemy: false, allowCustomPool: false);
		targetsByKey[key] = wardrobeTarget;
		ordered.Add(wardrobeTarget);
		friendlyTargets.Add(wardrobeTarget);
	}

	private void Role(string role, string name, string category, string subGroup, bool allowPool)
	{
		string text = "role." + role;
		if (!targetsByKey.ContainsKey(text))
		{
			WardrobeTarget wardrobeTarget = new WardrobeTarget(text, name, category, subGroup, isEnemy: true, allowPool);
			targetsByKey[text] = wardrobeTarget;
			ordered.Add(wardrobeTarget);
			enemyTargets.Add(wardrobeTarget);
			roleKeyIgnoreCase[role] = text;
		}
	}

	internal WardrobeTarget FindTarget(string key)
	{
		if (key == null || !targetsByKey.TryGetValue(key, out var value))
		{
			return null;
		}
		return value;
	}

	internal string NamedRole(string role)
	{
		if (string.IsNullOrEmpty(role))
		{
			return null;
		}
		if (!roleKeyIgnoreCase.TryGetValue(role, out var value))
		{
			return null;
		}
		return value;
	}

	internal bool IsEnemyTarget(string key)
	{
		if (key != null && targetsByKey.TryGetValue(key, out var value))
		{
			return value.IsEnemy;
		}
		return false;
	}

	private void LoadEnemyDefaults(string path)
	{
		if (string.IsNullOrEmpty(path) || !File.Exists(path))
		{
			return;
		}
		try
		{
			EnemyDefaultManifest enemyDefaultManifest = JsonConvert.DeserializeObject<EnemyDefaultManifest>(File.ReadAllText(path, Encoding.UTF8));
			if (enemyDefaultManifest?.roles != null)
			{
				foreach (KeyValuePair<string, string[]> role in enemyDefaultManifest.roles)
				{
					if (!string.IsNullOrEmpty(role.Key) && role.Value != null)
					{
						string[] array = (from v in role.Value.Where((string v) => !string.IsNullOrEmpty(v)).Select(CoerceEnemyMaskedVariant)
							where installed(v)
							select v).ToArray();
						if (array.Length != 0)
						{
							enemyRolePools[role.Key] = array;
						}
					}
				}
			}
			if (enemyDefaultManifest?.groupFallbacks == null)
			{
				return;
			}
			foreach (KeyValuePair<string, string[]> groupFallback in enemyDefaultManifest.groupFallbacks)
			{
				if (!string.IsNullOrEmpty(groupFallback.Key) && groupFallback.Value != null)
				{
					string[] array2 = (from v in groupFallback.Value.Where((string v) => !string.IsNullOrEmpty(v)).Select(CoerceEnemyMaskedVariant)
						where installed(v)
						select v).ToArray();
					if (array2.Length != 0)
					{
						enemyGroupPools[groupFallback.Key] = array2;
					}
				}
			}
		}
		catch (Exception ex)
		{
			warn("Enemy default appearance table: " + ex.Message);
		}
	}

	internal string CoerceEnemyMaskedVariant(string id)
	{
		if (id == "gfl2.alva.cn29186.base.default")
		{
			if (installed("gfl2.alva.cn29186.base.masked"))
			{
				return "gfl2.alva.cn29186.base.masked";
			}
		}
		else if (id == "gfl2.voymastina.cn29186.base.default" && installed("gfl2.voymastina.cn29186.base.masked"))
		{
			return "gfl2.voymastina.cn29186.base.masked";
		}
		return id;
	}

	private Dictionary<string, string> ReadRules()
	{
		if (!File.Exists(file))
		{
			return new Dictionary<string, string>(StringComparer.Ordinal);
		}
		return new Dictionary<string, string>(JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(file, Encoding.UTF8)) ?? throw new InvalidDataException("Invalid wardrobe assignment file."), StringComparer.Ordinal);
	}

	internal string GetRawRule(string key)
	{
		if (key == null || rules == null || !rules.TryGetValue(key, out var value))
		{
			return null;
		}
		return value;
	}

	internal OwnScavMode GetOwnScavMode()
	{
		string rawRule = GetRawRule("self.scav");
		if (!string.IsNullOrEmpty(rawRule))
		{
			switch (rawRule)
			{
			case "$sync_pmc":
			case "$default":
				break;
			case "$original":
				return OwnScavMode.Original;
			default:
				if (ParseCustomPool("self.scav", rawRule).Length == 0)
				{
					return OwnScavMode.SyncWithPmc;
				}
				return OwnScavMode.Custom;
			}
		}
		return OwnScavMode.SyncWithPmc;
	}

	internal EnemyAssignmentMode GetEnemyMode(string key)
	{
		string rawRule = GetRawRule(key);
		if (string.IsNullOrEmpty(rawRule) || rawRule == "$default")
		{
			return EnemyAssignmentMode.Default;
		}
		if (rawRule == "$original")
		{
			return EnemyAssignmentMode.Original;
		}
		if (ParseCustomPool(key, rawRule).Length == 0)
		{
			return EnemyAssignmentMode.Default;
		}
		return EnemyAssignmentMode.Custom;
	}

	internal string[] GetCustomPool(string key)
	{
		return ParseCustomPool(key, GetRawRule(key));
	}

	private string[] ParseCustomPool(string key, string raw)
	{
		if (!string.IsNullOrEmpty(raw))
		{
			switch (raw)
			{
			case "$original":
			case "$default":
			case "$sync_pmc":
				break;
			default:
			{
				bool flag = FindTarget(key)?.IsEnemy ?? false;
				if (raw.StartsWith("$pool:", StringComparison.Ordinal))
				{
					string text = raw.Substring("$pool:".Length);
					if (text.Length == 0)
					{
						return Array.Empty<string>();
					}
					List<string> list = new List<string>();
					string[] array = text.Split('|');
					for (int i = 0; i < array.Length; i++)
					{
						string text2 = array[i].Trim();
						if (flag)
						{
							text2 = CoerceEnemyMaskedVariant(text2);
						}
						if (text2.Length > 0 && IsAllowedPlayableForKey(key, text2) && !list.Contains(text2))
						{
							list.Add(text2);
						}
					}
					return list.ToArray();
				}
				string text3 = (flag ? CoerceEnemyMaskedVariant(raw) : raw);
				if (!IsAllowedPlayableForKey(key, text3))
				{
					return Array.Empty<string>();
				}
				return new string[1] { text3 };
			}
			}
		}
		return Array.Empty<string>();
	}

	internal string[] GetDefaultPool(string key)
	{
		if (string.IsNullOrEmpty(key))
		{
			return Array.Empty<string>();
		}
		if (key.StartsWith("role.", StringComparison.Ordinal))
		{
			string key2 = key.Substring(5);
			if (enemyRolePools.TryGetValue(key2, out var value) && value != null && value.Length != 0)
			{
				return value;
			}
		}
		if (enemyGroupPools.TryGetValue(key, out var value2) && value2 != null && value2.Length != 0)
		{
			return value2;
		}
		return Array.Empty<string>();
	}

	internal string DescribeEnemyDefault(string key, Func<string, WardrobeChoice> findChoice)
	{
		string[] defaultPool = GetDefaultPool(key);
		if (defaultPool.Length == 0)
		{
			return "未安装敌方默认包（将保持原版）";
		}
		if (defaultPool.Length == 1)
		{
			WardrobeChoice wardrobeChoice = findChoice?.Invoke(defaultPool[0]);
			if (wardrobeChoice == null)
			{
				return "";
			}
			return EnemySurfaceName(wardrobeChoice);
		}
		WardrobeChoice wardrobeChoice2 = findChoice?.Invoke(defaultPool[0]);
		return ((wardrobeChoice2 != null) ? EnemySurfaceName(wardrobeChoice2) : "少前2") + " 等 " + defaultPool.Length + " 套";
	}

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
		if (UseScavRole(target))
		{
			return target.Name;
		}
		if (choice?.Character == null)
		{
			return "";
		}
		string text = choice.Skin?.name;
		if (WardrobeCatalog.IsEnemyChoice(choice) && !string.IsNullOrWhiteSpace(text))
		{
			return CleanEnemyDisplayName(text);
		}
		return CleanEnemyDisplayName(choice.Character.name);
	}

	internal static string CleanEnemyDisplayName(string raw)
	{
		if (string.IsNullOrEmpty(raw))
		{
			return "";
		}
		string text = raw;
		if (text.StartsWith("【敌方】", StringComparison.Ordinal))
		{
			text = text.Substring(4);
		}
		int num = text.IndexOf(" (", StringComparison.Ordinal);
		if (num > 0)
		{
			text = text.Substring(0, num);
		}
		return text.Trim();
	}

	private static int StableSeedHash(string seed)
	{
		if (string.IsNullOrEmpty(seed))
		{
			return 0;
		}
		uint num = 2166136261u;
		for (int i = 0; i < seed.Length; i++)
		{
			num ^= seed[i];
			num *= 16777619;
		}
		return (int)(num & 0x7FFFFFFF);
	}

	private static string PickStable(string[] pool, string seed)
	{
		if (pool == null || pool.Length == 0)
		{
			return null;
		}
		if (pool.Length == 1)
		{
			return pool[0];
		}
		return pool[StableSeedHash(seed) % pool.Length];
	}

	internal bool TryResolveActor(string targetKey, string profileSeed, out string selection)
	{
		selection = null;
		if (string.IsNullOrEmpty(targetKey))
		{
			return false;
		}
		WardrobeTarget wardrobeTarget = FindTarget(targetKey);
		if (wardrobeTarget == null)
		{
			if (enemyGroupPools.TryGetValue(targetKey, out var value) && value.Length != 0)
			{
				selection = PickStable(value, profileSeed);
				return selection != null;
			}
			return false;
		}
		if (!wardrobeTarget.IsEnemy)
		{
			string rawRule = GetRawRule(targetKey);
			if (!string.IsNullOrEmpty(rawRule))
			{
				switch (rawRule)
				{
				case "$original":
				case "$default":
				case "$sync_pmc":
					break;
				default:
				{
					string[] array = ParseCustomPool(targetKey, rawRule);
					if (array.Length != 0)
					{
						selection = array[0];
						return true;
					}
					return false;
				}
				}
			}
			return false;
		}
		string rawRule2 = GetRawRule(targetKey);
		if (rawRule2 == "$original")
		{
			return true;
		}
		if (!string.IsNullOrEmpty(rawRule2) && rawRule2 != "$default")
		{
			string[] array2 = ParseCustomPool(targetKey, rawRule2);
			if (array2.Length != 0)
			{
				selection = CoerceEnemyMaskedVariant(wardrobeTarget.AllowCustomPool ? PickStable(array2, profileSeed) : array2[0]);
				return true;
			}
		}
		string[] defaultPool = GetDefaultPool(targetKey);
		if (defaultPool.Length != 0)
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
		if (string.IsNullOrEmpty(syncedSelection))
		{
			return null;
		}
		string rawRule = GetRawRule("player.remote");
		if (!string.IsNullOrEmpty(rawRule))
		{
			switch (rawRule)
			{
			case "$default":
			case "$sync_pmc":
				break;
			case "$original":
				return null;
			default:
			{
				string[] array = ParseCustomPool("player.remote", rawRule);
				if (array.Length == 0)
				{
					return null;
				}
				return array[0];
			}
			}
		}
		if (!showSynced)
		{
			return null;
		}
		return syncedSelection;
	}

	internal void Assign(string key, string modelIdOrNull)
	{
		WardrobeTarget wardrobeTarget = FindTarget(key);
		if (wardrobeTarget == null)
		{
			throw new ArgumentException("Unknown actor assignment target: " + key);
		}
		if (modelIdOrNull != null && modelIdOrNull != "$original" && modelIdOrNull != "$default" && modelIdOrNull != "$sync_pmc")
		{
			if (wardrobeTarget.IsEnemy)
			{
				modelIdOrNull = CoerceEnemyMaskedVariant(modelIdOrNull);
			}
			if (!IsAllowedPlayableForKey(key, modelIdOrNull))
			{
				throw new ArgumentException("Selected playable appearance is not allowed or installed: " + modelIdOrNull);
			}
		}
		WriteRule(key, modelIdOrNull);
	}

	internal void AssignPool(string key, IList<string> playableIds)
	{
		WardrobeTarget wardrobeTarget = FindTarget(key);
		if (wardrobeTarget == null || !wardrobeTarget.IsEnemy)
		{
			throw new ArgumentException("Target does not support custom enemy pool.");
		}
		if (playableIds == null || playableIds.Count == 0)
		{
			WriteRule(key, null);
			return;
		}
		List<string> list = new List<string>(playableIds.Count);
		for (int i = 0; i < playableIds.Count; i++)
		{
			string text = CoerceEnemyMaskedVariant(playableIds[i]);
			if (!string.IsNullOrEmpty(text) && IsAllowedPlayableForKey(key, text) && !list.Contains(text))
			{
				list.Add(text);
			}
		}
		if (list.Count == 0)
		{
			WriteRule(key, null);
		}
		else if (!wardrobeTarget.AllowCustomPool || list.Count == 1)
		{
			WriteRule(key, list[0]);
		}
		else
		{
			WriteRule(key, "$pool:" + string.Join("|", list));
		}
	}

	internal void SetCategoryEnemiesMode(string category, EnemyAssignmentMode mode)
	{
		string valueOrNull = ((mode == EnemyAssignmentMode.Original) ? "$original" : null);
		foreach (WardrobeTarget enemyTarget in enemyTargets)
		{
			if (string.Equals(enemyTarget.Category, category, StringComparison.Ordinal))
			{
				WriteRule(enemyTarget.Key, valueOrNull);
			}
		}
	}

	internal void SetAllEnemiesMode(EnemyAssignmentMode mode)
	{
		string valueOrNull = ((mode == EnemyAssignmentMode.Original) ? "$original" : null);
		foreach (WardrobeTarget enemyTarget in enemyTargets)
		{
			WriteRule(enemyTarget.Key, valueOrNull);
		}
	}

	private void WriteRule(string key, string valueOrNull)
	{
		string directoryName = Path.GetDirectoryName(file);
		if (!string.IsNullOrEmpty(directoryName))
		{
			Directory.CreateDirectory(directoryName);
		}
		using (new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
		{
			Dictionary<string, string> dictionary;
			try
			{
				dictionary = ReadRules();
			}
			catch (Exception ex) when (ex is JsonException || ex is InvalidDataException)
			{
				string text = file + "." + Guid.NewGuid().ToString("N") + ".invalid";
				File.Copy(file, text);
				warn("Preserved unreadable appearance rules in " + text);
				dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
			}
			dictionary.Remove("ai");
			dictionary.Remove("ally");
			dictionary.Remove("escort");
			dictionary.Remove("enemy");
			dictionary.Remove("enemy.usec");
			dictionary.Remove("enemy.bear");
			dictionary.Remove("enemy.scav");
			dictionary.Remove("enemy.boss");
			dictionary.Remove("enemy.follower");
			dictionary.Remove("enemy.other");
			if (string.IsNullOrEmpty(valueOrNull) || valueOrNull == "$default" || (key == "self.scav" && valueOrNull == "$sync_pmc"))
			{
				dictionary.Remove(key);
			}
			else
			{
				dictionary[key] = valueOrNull;
			}
			string text2 = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
			try
			{
				File.WriteAllText(text2, JsonConvert.SerializeObject(dictionary, Formatting.Indented), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				if (File.Exists(file))
				{
					File.Replace(text2, file, null);
				}
				else
				{
					File.Move(text2, file);
				}
			}
			finally
			{
				if (File.Exists(text2))
				{
					File.Delete(text2);
				}
			}
			rules = dictionary;
		}
		changed?.Invoke();
	}
}
