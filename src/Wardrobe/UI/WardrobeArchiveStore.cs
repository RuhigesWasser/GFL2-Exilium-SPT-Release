using System;
using System.Collections.Generic;
using System.IO;
using Gfl2.Destroyer.Rendering;
using Newtonsoft.Json;

namespace Gfl2.Destroyer;

internal static class WardrobeArchiveStore
{
	private static readonly Dictionary<string, CharacterArchiveEntry> ById = new Dictionary<string, CharacterArchiveEntry>(StringComparer.OrdinalIgnoreCase);

	private static bool loaded;

	private static string loadedRoot;

	internal static CharacterArchiveEntry Get(string rootDir, WardrobeCharacter character)
	{
		EnsureLoaded(rootDir);
		string text = character?.id ?? "";
		if (!string.IsNullOrEmpty(text) && ById.TryGetValue(text, out var value) && value != null)
		{
			return value;
		}
		bool flag = WardrobeCatalog.IsEnemyCharacter(character);
		return new CharacterArchiveEntry
		{
			id = text,
			camp = (flag ? "战区敌对武装" : "艾莫号战术小队"),
			campLogo = (flag ? "camp_varjager" : "camp_elmo"),
			weapon = (flag ? "战区制式火器" : EchelonSettings.DescribeDollSignature(text).GunLabel),
			cv = (flag ? "战区无线电通讯" : "少前2原版日配"),
			address = (flag ? "敌对目标" : "指挥官"),
			persona = (flag ? "艾莫号战术数据库已归档敌方作战单位。" : "登记于艾莫号整备室的精英战术人形。"),
			bio = (flag ? "活跃于塔科夫封锁区的敌对作战人员，交战时请注意掩体协同与火力压制。" : "已完成心智云图校准与素体整备，随时可响应指挥官的外勤部署指令。"),
			greeting = (flag ? "「【索敌通报】侦测到前方敌对武装反应。」" : "「整备完毕，随时听候您的差遣，指挥官。」")
		};
	}

	private static void EnsureLoaded(string rootDir)
	{
		if (loaded && string.Equals(loadedRoot, rootDir, StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		loaded = true;
		loadedRoot = rootDir ?? "";
		ById.Clear();
		if (string.IsNullOrEmpty(rootDir))
		{
			return;
		}
		try
		{
			string path = Path.Combine(rootDir, "WardrobeUI", "character-archives.json");
			if (!File.Exists(path))
			{
				return;
			}
			CharacterArchiveCatalog characterArchiveCatalog = JsonConvert.DeserializeObject<CharacterArchiveCatalog>(File.ReadAllText(path));
			if (characterArchiveCatalog?.entries == null)
			{
				return;
			}
			for (int i = 0; i < characterArchiveCatalog.entries.Length; i++)
			{
				CharacterArchiveEntry characterArchiveEntry = characterArchiveCatalog.entries[i];
				if (characterArchiveEntry != null && !string.IsNullOrEmpty(characterArchiveEntry.id))
				{
					ById[characterArchiveEntry.id] = characterArchiveEntry;
				}
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("[GFL2-Refit] Could not read character-archives.json: " + ex.Message);
		}
	}
}
