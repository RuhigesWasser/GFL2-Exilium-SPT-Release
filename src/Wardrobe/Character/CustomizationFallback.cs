using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.Customization;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer;

internal static class CustomizationFallback
{
	private static readonly EBodyModelPart[] VisualParts = new EBodyModelPart[4]
	{
		EBodyModelPart.Body,
		EBodyModelPart.Feet,
		EBodyModelPart.Head,
		EBodyModelPart.Hands
	};

	private static CustomizationSolver cachedSolver;

	private static object cachedAssets;

	private static HashSet<string> shippedBundles;

	private static readonly Dictionary<int, MongoID> fallbackCache = new Dictionary<int, MongoID>();

	private static readonly HashSet<string> logged = new HashSet<string>(StringComparer.Ordinal);

	internal static void Reset()
	{
		cachedSolver = null;
		cachedAssets = null;
		shippedBundles = null;
		fallbackCache.Clear();
		logged.Clear();
	}

	internal static void SanitizeProfile(Profile profile)
	{
		if (profile?.Customization != null)
		{
			EPlayerSide side = ((profile.Info == null) ? EPlayerSide.Usec : profile.Info.Side);
			Sanitize(profile.Customization, side, includeHands: true, includeVoice: true);
			EnforceEnemyMaleMilitaryVoice(profile);
		}
	}

	internal static void SanitizeVoiceOnly(Profile profile)
	{
		if (profile?.Customization != null)
		{
			EPlayerSide side = ((profile.Info == null) ? EPlayerSide.Usec : profile.Info.Side);
			SanitizeVoiceOnly(profile.Customization, side);
			EnforceEnemyMaleMilitaryVoice(profile);
		}
	}

	private static void EnforceEnemyMaleMilitaryVoice(Profile profile)
	{
		if (profile?.Customization == null || profile.Info?.Settings == null || string.IsNullOrEmpty(profile.Id) || !Singleton<CustomizationSolver>.Instantiated)
		{
			return;
		}
		CustomizationSolver instance = Singleton<CustomizationSolver>.Instance;
		if (instance?._voices == null)
		{
			return;
		}
		DestroyerAppearance instance2 = DestroyerAppearance.Instance;
		string equipment = profile.Inventory?.Equipment?.Id.ToString();
		if (instance2 != null && (instance2.IsSelfProfile(profile.Id) || instance2.IsEscortActor(profile.Id, equipment) || instance2.IsFriendlyActor(profile.Id, equipment, null)))
		{
			return;
		}
		WildSpawnType role = profile.Info.Settings.Role;
		bool num = role == WildSpawnType.pmcUSEC || role == WildSpawnType.exUsec;
		bool flag = role == WildSpawnType.pmcBEAR;
		bool flag2 = role == WildSpawnType.pmcBot;
		if (!num && !flag && !flag2)
		{
			return;
		}
		if (profile.Customization.TryGetValue(EBodyModelPart.Voice, out var value) && instance._voices.TryGetValue(value, out var value2) && value2 != null && !string.IsNullOrEmpty(value2.Name))
		{
			string name = value2.Name;
			int num2;
			if (!flag2)
			{
				num2 = ((flag ? name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase) : name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase)) ? 1 : 0);
			}
			else
			{
				if (name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase))
				{
					goto IL_0168;
				}
				num2 = (name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
			}
			if (num2 != 0)
			{
				goto IL_0168;
			}
		}
		goto IL_0173;
		IL_0168:
		if (HasValidVoice(instance, value))
		{
			return;
		}
		goto IL_0173;
		IL_0173:
		List<MongoID> list = new List<MongoID>(8);
		foreach (KeyValuePair<MongoID, CustomizationPlayerVoice> voice in instance._voices)
		{
			CustomizationPlayerVoice value3 = voice.Value;
			if (value3 == null || string.IsNullOrEmpty(value3.Name))
			{
				continue;
			}
			int num3;
			if (!flag2)
			{
				num3 = ((flag ? value3.Name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase) : value3.Name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase)) ? 1 : 0);
			}
			else
			{
				if (value3.Name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase))
				{
					goto IL_020f;
				}
				num3 = (value3.Name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
			}
			if (num3 == 0)
			{
				continue;
			}
			goto IL_020f;
			IL_020f:
			if (HasValidVoice(instance, voice.Key))
			{
				list.Add(voice.Key);
			}
		}
		if (list.Count != 0)
		{
			list.Sort((MongoID a, MongoID b) => string.CompareOrdinal(a.ToString(), b.ToString()));
			uint num4 = 2166136261u;
			for (int num5 = 0; num5 < profile.Id.Length; num5++)
			{
				num4 = (num4 ^ profile.Id[num5]) * 16777619;
			}
			profile.Customization[EBodyModelPart.Voice] = list[(int)(num4 % (uint)list.Count)];
		}
	}

	internal static void SanitizeVoiceOnly(Dictionary<EBodyModelPart, MongoID> customization, EPlayerSide side)
	{
		if (customization == null || !Singleton<CustomizationSolver>.Instantiated)
		{
			return;
		}
		CustomizationSolver instance = Singleton<CustomizationSolver>.Instance;
		if (instance != null)
		{
			if (cachedSolver != instance)
			{
				cachedSolver = instance;
				fallbackCache.Clear();
			}
			if ((!customization.TryGetValue(EBodyModelPart.Voice, out var value) || !HasValidVoice(instance, value)) && TryGetFallback(instance, side, EBodyModelPart.Voice, out var result))
			{
				LogReplacement(EBodyModelPart.Voice, customization.TryGetValue(EBodyModelPart.Voice, out var value2) ? value2.ToString() : "<missing>", result);
				customization[EBodyModelPart.Voice] = result;
			}
		}
	}

	internal static void SanitizeVisual(PlayerVisualRepresentation visual)
	{
		if (visual?.Customization != null)
		{
			EPlayerSide side = ((visual.Info == null) ? EPlayerSide.Usec : visual.Info.Side);
			bool includeHands = visual.Customization.ContainsKey(EBodyModelPart.Hands);
			bool includeVoice = visual.Customization.ContainsKey(EBodyModelPart.Voice);
			Sanitize(visual.Customization, side, includeHands, includeVoice);
		}
	}

	internal static void Sanitize(Dictionary<EBodyModelPart, MongoID> customization, EPlayerSide side, bool includeHands, bool includeVoice)
	{
		if (customization == null || !Singleton<CustomizationSolver>.Instantiated)
		{
			return;
		}
		CustomizationSolver instance = Singleton<CustomizationSolver>.Instance;
		if (instance == null)
		{
			return;
		}
		if (cachedSolver != instance)
		{
			cachedSolver = instance;
			fallbackCache.Clear();
		}
		for (int i = 0; i < VisualParts.Length; i++)
		{
			EBodyModelPart eBodyModelPart = VisualParts[i];
			if ((eBodyModelPart != EBodyModelPart.Hands || includeHands || customization.ContainsKey(eBodyModelPart)) && (!customization.TryGetValue(eBodyModelPart, out var value) || !HasValidBundle(instance, value)) && TryGetFallback(instance, side, eBodyModelPart, out var result))
			{
				LogReplacement(eBodyModelPart, customization.TryGetValue(eBodyModelPart, out var value2) ? value2.ToString() : "<missing>", result);
				customization[eBodyModelPart] = result;
			}
		}
		if (includeVoice && (!customization.TryGetValue(EBodyModelPart.Voice, out var value3) || !HasValidVoice(instance, value3)) && TryGetFallback(instance, side, EBodyModelPart.Voice, out var result2))
		{
			LogReplacement(EBodyModelPart.Voice, customization.TryGetValue(EBodyModelPart.Voice, out var value4) ? value4.ToString() : "<missing>", result2);
			customization[EBodyModelPart.Voice] = result2;
		}
	}

	internal static void FilterValidResources(ref ICollection<ResourceKey> resources)
	{
		if (resources == null || resources.Count == 0)
		{
			return;
		}
		bool flag = false;
		foreach (ResourceKey resource in resources)
		{
			if (resource == null || string.IsNullOrEmpty(resource.path) || !IsBundleAvailable(resource.path))
			{
				flag = true;
				break;
			}
		}
		if (!flag)
		{
			return;
		}
		List<ResourceKey> list = new List<ResourceKey>(resources.Count);
		foreach (ResourceKey resource2 in resources)
		{
			if (resource2 != null && !string.IsNullOrEmpty(resource2.path) && IsBundleAvailable(resource2.path))
			{
				list.Add(resource2);
			}
			else if (resource2 != null && !string.IsNullOrEmpty(resource2.path) && logged.Add("drop-res:" + resource2.path) && Plugin.Log != null)
			{
				Plugin.Log.LogWarning("Skipped unshipped resource bundle during pool load: " + resource2.path);
			}
		}
		resources = list;
	}

	private static string NormalizeBundleKey(string path)
	{
		return path.Replace('\\', '/').TrimStart('/');
	}

	private static HashSet<string> GetShippedBundles()
	{
		if (!Singleton<IEasyAssets>.Instantiated)
		{
			return null;
		}
		object instance = Singleton<IEasyAssets>.Instance;
		if (instance == null)
		{
			return null;
		}
		if (cachedAssets == instance && shippedBundles != null)
		{
			return shippedBundles;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			Type type = instance.GetType();
			object obj = AccessTools.Field(type, "Manifest")?.GetValue(instance) ?? AccessTools.Property(type, "Manifest")?.GetValue(instance, null);
			if (obj != null && obj.GetType().GetMethod("GetAllAssetBundles", Type.EmptyTypes)?.Invoke(obj, null) is string[] array)
			{
				for (int i = 0; i < array.Length; i++)
				{
					if (!string.IsNullOrEmpty(array[i]))
					{
						hashSet.Add(NormalizeBundleKey(array[i]));
					}
				}
			}
			object obj2 = AccessTools.Property(type, "System")?.GetValue(instance, null) ?? AccessTools.Field(type, "System")?.GetValue(instance);
			if (((obj2 == null) ? null : (AccessTools.Field(obj2.GetType(), "Nodes")?.GetValue(obj2) ?? AccessTools.Property(obj2.GetType(), "Nodes")?.GetValue(obj2, null))) is IDictionary dictionary)
			{
				foreach (object key in dictionary.Keys)
				{
					if (key is string text && !string.IsNullOrEmpty(text))
					{
						hashSet.Add(NormalizeBundleKey(text));
					}
				}
			}
		}
		catch (Exception ex)
		{
			if (Plugin.Log != null)
			{
				Plugin.Log.LogWarning("EasyAssets bundle manifest inspection failed: " + ex.GetBaseException().Message);
			}
		}
		if (hashSet.Count > 0)
		{
			cachedAssets = instance;
			shippedBundles = hashSet;
			fallbackCache.Clear();
			return shippedBundles;
		}
		return null;
	}

	private static bool IsBundleAvailable(string path)
	{
		if (string.IsNullOrEmpty(path))
		{
			return false;
		}
		string text = NormalizeBundleKey(path);
		return GetShippedBundles()?.Contains(text) ?? File.Exists(Path.Combine(Application.streamingAssetsPath, "Windows", text));
	}

	private static bool HasValidBundle(CustomizationSolver solver, MongoID id)
	{
		ResourceKey bundle = solver.GetBundle(id);
		if (bundle != null && !string.IsNullOrEmpty(bundle.path))
		{
			return IsBundleAvailable(bundle.path);
		}
		return false;
	}

	private static bool HasValidVoice(CustomizationSolver solver, MongoID id)
	{
		CustomizationPlayerVoice voice = solver.GetVoice(id);
		if (voice != null)
		{
			return !string.IsNullOrEmpty(voice.Name);
		}
		return false;
	}

	private static bool TryGetFallback(CustomizationSolver solver, EPlayerSide side, EBodyModelPart part, out MongoID result)
	{
		int key = ((int)side << 8) | (int)part;
		if (fallbackCache.TryGetValue(key, out result))
		{
			return true;
		}
		int num = part switch
		{
			EBodyModelPart.Head => SelectHeadFallback(solver, side, out result) ? 1 : 0,
			EBodyModelPart.Voice => SelectVoiceFallback(solver, side, out result) ? 1 : 0,
			_ => SelectClothingFallback(solver, side, part, out result) ? 1 : 0,
		};
		if (num != 0)
		{
			fallbackCache[key] = result;
		}
		return (byte)num != 0;
	}

	private static bool MatchesSide(EPlayerSide[] sides, EPlayerSide desired)
	{
		if (sides == null)
		{
			return false;
		}
		for (int i = 0; i < sides.Length; i++)
		{
			if (sides[i] == desired)
			{
				return true;
			}
		}
		return false;
	}

	private static int ScoreClothing(CustomizationClothing item, EPlayerSide desired)
	{
		int num = 0;
		if (item.Prefab.path.IndexOf("nonmesh", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			num -= 500;
		}
		if (item.Prefab.path.StartsWith("assets/content/", StringComparison.OrdinalIgnoreCase))
		{
			num += 100;
		}
		if (!item.IntegratedArmorVest)
		{
			num += 20;
		}
		if (MatchesSide(item.Side, desired))
		{
			num += 10;
		}
		else if (desired == EPlayerSide.Savage && MatchesSide(item.Side, EPlayerSide.Usec))
		{
			num += 5;
		}
		else if (MatchesSide(item.Side, EPlayerSide.Usec))
		{
			num += 2;
		}
		return num;
	}

	private static bool SelectHeadFallback(CustomizationSolver solver, EPlayerSide side, out MongoID bestId)
	{
		bestId = default(MongoID);
		if (solver._headTemplates == null)
		{
			return false;
		}
		int num = -1;
		string strB = null;
		foreach (KeyValuePair<MongoID, CustomizationHead> headTemplate in solver._headTemplates)
		{
			CustomizationHead value = headTemplate.Value;
			if (value != null && !(value.Prefab == null) && IsBundleAvailable(value.Prefab.path))
			{
				int num2 = ScoreClothing(value, side);
				string text = headTemplate.Key.ToString();
				if (num2 > num || (num2 == num && string.CompareOrdinal(text, strB) < 0))
				{
					num = num2;
					strB = text;
					bestId = headTemplate.Key;
				}
			}
		}
		return num >= 0;
	}

	private static bool SelectClothingFallback(CustomizationSolver solver, EPlayerSide side, EBodyModelPart part, out MongoID bestId)
	{
		bestId = default(MongoID);
		if (solver._customizationClothingTemplates == null)
		{
			return false;
		}
		int num = -1;
		string strB = null;
		foreach (KeyValuePair<MongoID, CustomizationClothing> customizationClothingTemplate in solver._customizationClothingTemplates)
		{
			CustomizationClothing value = customizationClothingTemplate.Value;
			if (value != null && value.BodyPart == part && !(value.Prefab == null) && IsBundleAvailable(value.Prefab.path))
			{
				int num2 = ScoreClothing(value, side);
				string text = customizationClothingTemplate.Key.ToString();
				if (num2 > num || (num2 == num && string.CompareOrdinal(text, strB) < 0))
				{
					num = num2;
					strB = text;
					bestId = customizationClothingTemplate.Key;
				}
			}
		}
		return num >= 0;
	}

	private static bool SelectVoiceFallback(CustomizationSolver solver, EPlayerSide side, out MongoID bestId)
	{
		bestId = default(MongoID);
		if (solver._voices == null)
		{
			return false;
		}
		int num = -1;
		string strB = null;
		string value = side switch
		{
			EPlayerSide.Savage => "Scav_",
			EPlayerSide.Bear => "Bear_",
			_ => "Usec_",
		};
		foreach (KeyValuePair<MongoID, CustomizationPlayerVoice> voice in solver._voices)
		{
			CustomizationPlayerVoice value2 = voice.Value;
			if (value2 != null && !string.IsNullOrEmpty(value2.Name))
			{
				int num2 = 0;
				if (value2.Name.StartsWith(value, StringComparison.OrdinalIgnoreCase))
				{
					num2 += 100;
				}
				else if (value2.Name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase) || value2.Name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase))
				{
					num2 += 50;
				}
				if (MatchesSide(value2.Side, side))
				{
					num2 += 10;
				}
				else if (MatchesSide(value2.Side, EPlayerSide.Usec))
				{
					num2 += 2;
				}
				string text = voice.Key.ToString();
				if (num2 > num || (num2 == num && string.CompareOrdinal(text, strB) < 0))
				{
					num = num2;
					strB = text;
					bestId = voice.Key;
				}
			}
		}
		return num >= 0;
	}

	private static void LogReplacement(EBodyModelPart part, string missing, MongoID replacement)
	{
		string item = part.ToString() + ":" + missing;
		if (logged.Add(item) && Plugin.Log != null)
		{
			Plugin.Log.LogInfo(string.Concat("Substituted missing ", part.ToString(), " customization ", missing, " with stock template ", replacement, "."));
		}
	}
}
