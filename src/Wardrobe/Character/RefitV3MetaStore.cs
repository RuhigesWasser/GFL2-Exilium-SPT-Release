using System;
using System.Collections.Generic;
using System.IO;
using Gfl2.Destroyer.Rendering;
using Newtonsoft.Json;

namespace Gfl2.Destroyer;

internal static class RefitV3MetaStore
{
	private static RefitV3MetaDocument doc;

	private static string loadedRoot;

	private static readonly Dictionary<string, RefitV3SquadSpec> SquadByKey = new Dictionary<string, RefitV3SquadSpec>(StringComparer.OrdinalIgnoreCase);

	internal static RefitV3MetaDocument EnsureLoaded(string rootDir)
	{
		if (doc != null && string.Equals(loadedRoot, rootDir, StringComparison.OrdinalIgnoreCase))
		{
			return doc;
		}
		loadedRoot = rootDir ?? "";
		SquadByKey.Clear();
		doc = null;
		if (!string.IsNullOrEmpty(rootDir))
		{
			try
			{
				string path = Path.Combine(rootDir, "WardrobeUI", "refit-v3-meta.json");
				if (File.Exists(path))
				{
					doc = JsonConvert.DeserializeObject<RefitV3MetaDocument>(File.ReadAllText(path));
				}
			}
			catch (Exception ex)
			{
				Plugin.Log?.LogWarning("[GFL2-RefitV3] Failed reading refit-v3-meta.json: " + ex.Message);
			}
		}
		if (doc == null)
		{
			doc = new RefitV3MetaDocument();
		}
		if (doc.squads != null)
		{
			for (int i = 0; i < doc.squads.Length; i++)
			{
				RefitV3SquadSpec refitV3SquadSpec = doc.squads[i];
				if (refitV3SquadSpec != null && !string.IsNullOrEmpty(refitV3SquadSpec.key))
				{
					if (string.IsNullOrEmpty(refitV3SquadSpec.shortName))
					{
						refitV3SquadSpec.shortName = refitV3SquadSpec.name;
					}
					SquadByKey[refitV3SquadSpec.key] = refitV3SquadSpec;
				}
			}
		}
		return doc;
	}

	internal static RefitV3SquadSpec GetCharacterSquad(string rootDir, string charId)
	{
		RefitV3MetaDocument refitV3MetaDocument = EnsureLoaded(rootDir);
		if (!string.IsNullOrEmpty(charId) && refitV3MetaDocument.characters != null && refitV3MetaDocument.characters.TryGetValue(charId, out var value) && value != null)
		{
			string effectiveSquadKey = value.EffectiveSquadKey;
			if (!string.IsNullOrEmpty(effectiveSquadKey) && SquadByKey.TryGetValue(effectiveSquadKey, out var value2) && value2 != null)
			{
				return value2;
			}
			if (!string.IsNullOrEmpty(value.squadName))
			{
				return new RefitV3SquadSpec
				{
					key = ((!string.IsNullOrEmpty(effectiveSquadKey)) ? effectiveSquadKey : "elmo_ce"),
					name = value.squadName,
					shortName = value.squadName,
					logo = ((!string.IsNullOrEmpty(value.logoKey)) ? value.logoKey : "Img_CampLogo_ElmoG")
				};
			}
		}
		if (SquadByKey.TryGetValue("elmo_ce", out var value3) && value3 != null)
		{
			return value3;
		}
		return new RefitV3SquadSpec
		{
			key = "elmo_ce",
			name = "艾莫号·综合小队",
			shortName = "艾莫号·综合",
			logo = "Img_CampLogo_ElmoG",
			sub = "驻车于艾莫号的跨职能精锐人形序列。"
		};
	}

	internal static string GetEnemyIntelBrief(string rootDir, string enemyKey)
	{
		RefitV3MetaDocument refitV3MetaDocument = EnsureLoaded(rootDir);
		if (!string.IsNullOrEmpty(enemyKey) && refitV3MetaDocument.enemyIntel != null && refitV3MetaDocument.enemyIntel.TryGetValue(enemyKey, out var value) && !string.IsNullOrEmpty(value?.intelBrief))
		{
			return value.intelBrief;
		}
		return null;
	}
}
