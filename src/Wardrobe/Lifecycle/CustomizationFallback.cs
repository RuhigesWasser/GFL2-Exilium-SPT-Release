using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.Customization;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Profiles and companion hires saved with uninstalled clothing/head/voice mods
    // carry MongoIDs missing from CustomizationSolver or referencing unshipped bundles. In EFT:
    // - Profile.GetAllPrefabPaths yields null/missing ResourceKeys -> ObjectsFactory.Pools / EasyAssets throws
    // - Player.Init dereferences GetVoice(id).Name -> throws NRE
    // - PlayerBody.Init throws ArgumentException when EasyAssets cannot load an unshipped bundle (e.g. bear_head.bundle)
    // Substitute missing or unshipped entries with verified shipped stock templates for that side.
    internal static class CustomizationFallback
    {
        private static readonly EBodyModelPart[] VisualParts =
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
            if (profile?.Customization == null) return;
            var side = profile.Info != null ? profile.Info.Side : EPlayerSide.Usec;
            Sanitize(profile.Customization, side, includeHands: true, includeVoice: true);
            EnforceEnemyMaleMilitaryVoice(profile);
        }

        internal static void SanitizeVoiceOnly(Profile profile)
        {
            if (profile?.Customization == null) return;
            var side = profile.Info != null ? profile.Info.Side : EPlayerSide.Usec;
            SanitizeVoiceOnly(profile.Customization, side);
            EnforceEnemyMaleMilitaryVoice(profile);
        }

        // Ensures hostile AI Raiders (pmcBot -> raider_survey), USEC/Rogues (manni_squad) and BEAR (bear_mks)
        // always load authentic shipped male USEC/BEAR voice bundles for B3/B5 helmet DSP, never Scav_1..6 or GFLVoices anime packs.
        private static void EnforceEnemyMaleMilitaryVoice(Profile profile)
        {
            if (profile?.Customization == null || profile.Info?.Settings == null || string.IsNullOrEmpty(profile.Id))
                return;
            if (!Singleton<CustomizationSolver>.Instantiated)
                return;
            var solver = Singleton<CustomizationSolver>.Instance;
            if (solver?._voices == null)
                return;

            WildSpawnType role = profile.Info.Settings.Role;
            bool needUsec = role == WildSpawnType.pmcUSEC || role == WildSpawnType.exUsec;
            bool needBear = role == WildSpawnType.pmcBEAR;
            bool needRaider = role == WildSpawnType.pmcBot;
            if (!needUsec && !needBear && !needRaider)
                return;
            // Non-military roles never use this override. Avoid a world roster scan for them.
            if (ProtectedMilitaryVoice(profile)) return;

            if (profile.Customization.TryGetValue(EBodyModelPart.Voice, out var curId) &&
                solver._voices.TryGetValue(curId, out var curVoice) &&
                curVoice != null && !string.IsNullOrEmpty(curVoice.Name))
            {
                string vn = curVoice.Name;
                bool ok = needRaider
                    ? (vn.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase) || vn.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase))
                    : needBear
                        ? vn.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase)
                        : vn.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase);
                if (ok && HasValidVoice(solver, curId))
                    return;
            }

            var candidates = new List<MongoID>(8);
            foreach (var kv in solver._voices)
            {
                var v = kv.Value;
                if (v == null || string.IsNullOrEmpty(v.Name)) continue;
                bool match = needRaider
                    ? (v.Name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase) || v.Name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase))
                    : needBear
                        ? v.Name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase)
                        : v.Name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase);
                if (match && HasValidVoice(solver, kv.Key))
                    candidates.Add(kv.Key);
            }
            if (candidates.Count == 0)
                return;
            candidates.Sort((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));
            uint h = 2166136261u;
            var id = profile.Id;
            for (int i = 0; i < id.Length; i++)
                h = (h ^ id[i]) * 16777619u;
            profile.Customization[EBodyModelPart.Voice] = candidates[(int)(h % (uint)candidates.Count)];
        }

        private static bool ProtectedMilitaryVoice(Profile profile)
        {
            var app = DestroyerAppearance.Instance;
            string eqId = profile.Inventory?.Equipment?.Id.ToString();
            return app != null && (app.IsSelfProfile(profile.Id) || app.IsEscortActor(profile.Id, eqId) || app.IsFriendlyActor(profile.Id, eqId, null));
        }

        internal static void SanitizeVoiceOnly(Il2CppSystem.Collections.Generic.Dictionary<EBodyModelPart, MongoID> customization, EPlayerSide side)
        {
            if (customization == null || !Singleton<CustomizationSolver>.Instantiated) return;
            var solver = Singleton<CustomizationSolver>.Instance;
            if (solver == null) return;
            if (!Gfl2Ref.Same(cachedSolver, solver))
            {
                cachedSolver = solver;
                fallbackCache.Clear();
            }
            if (!customization.TryGetValue(EBodyModelPart.Voice, out var currentVoice) || !HasValidVoice(solver, currentVoice))
            {
                if (TryGetFallback(solver, side, EBodyModelPart.Voice, out var replacementVoice))
                {
                    LogReplacement(EBodyModelPart.Voice, customization.TryGetValue(EBodyModelPart.Voice, out var oldVoice) ? oldVoice.ToString() : "<missing>", replacementVoice);
                    customization[EBodyModelPart.Voice] = replacementVoice;
                }
            }
        }

        internal static void SanitizeVisual(PlayerVisualRepresentation visual)
        {
            if (visual?.Customization == null) return;
            var side = visual.Info != null ? visual.Info.Side : EPlayerSide.Usec;
            bool hasHands = visual.Customization.ContainsKey(EBodyModelPart.Hands);
            bool hasVoice = visual.Customization.ContainsKey(EBodyModelPart.Voice);
            Sanitize(visual.Customization, side, includeHands: hasHands, includeVoice: hasVoice);
        }

        internal static void Sanitize(
            Il2CppSystem.Collections.Generic.Dictionary<EBodyModelPart, MongoID> customization,
            EPlayerSide side,
            bool includeHands,
            bool includeVoice)
        {
            if (customization == null || !Singleton<CustomizationSolver>.Instantiated) return;
            var solver = Singleton<CustomizationSolver>.Instance;
            if (solver == null) return;
            if (!Gfl2Ref.Same(cachedSolver, solver))
            {
                cachedSolver = solver;
                fallbackCache.Clear();
            }

            for (int i = 0; i < VisualParts.Length; i++)
            {
                var part = VisualParts[i];
                if (part == EBodyModelPart.Hands && !includeHands && !customization.ContainsKey(part))
                    continue;
                if (customization.TryGetValue(part, out var current) && HasValidBundle(solver, current))
                    continue;
                if (TryGetFallback(solver, side, part, out var replacement))
                {
                    LogReplacement(part, customization.TryGetValue(part, out var old) ? old.ToString() : "<missing>", replacement);
                    customization[part] = replacement;
                }
            }

            if (includeVoice)
            {
                if (!customization.TryGetValue(EBodyModelPart.Voice, out var currentVoice) || !HasValidVoice(solver, currentVoice))
                {
                    if (TryGetFallback(solver, side, EBodyModelPart.Voice, out var replacementVoice))
                    {
                        LogReplacement(EBodyModelPart.Voice, customization.TryGetValue(EBodyModelPart.Voice, out var oldVoice) ? oldVoice.ToString() : "<missing>", replacementVoice);
                        customization[EBodyModelPart.Voice] = replacementVoice;
                    }
                }
            }
        }

        // Only for our private, fully enumerated seat snapshot. Keep the same validation
        // order and second pass on an invalid key, including late manifest/disk fallback.
        internal static void FilterEscortResources(List<ResourceKey> keys)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                var r = keys[i];
                string path = r == null ? null : r.path;
                if (!string.IsNullOrEmpty(path) && IsBundleAvailable(path)) continue;
                keys.RemoveAll(ShouldDropResource);
                break;
            }
        }

        private static bool ShouldDropResource(ResourceKey r)
        {
            string path = r == null ? null : r.path;
            if (string.IsNullOrEmpty(path)) return true;
            if (IsBundleAvailable(path)) return false;
            if (logged.Add("drop-res:" + path) && Rendering.Plugin.Log != null)
                Rendering.Plugin.Log.LogWarning("Skipped unshipped resource bundle during pool load: " + path);
            return true;
        }

        internal static void FilterValidResources(ref Il2CppSystem.Collections.Generic.ICollection<ResourceKey> resources)
        {
            if (resources == null || resources.Count == 0) return;
            var enumerable = resources.Cast<Il2CppSystem.Collections.Generic.IEnumerable<ResourceKey>>();
            bool hasInvalid = false;
            var e1 = enumerable.GetEnumerator();
            while (e1.MoveNext())
            {
                var r = e1.Current;
                // Each IL2CPP path getter can marshal a string. Keep it only for this iteration.
                string path = r == null ? null : r.path;
                if (string.IsNullOrEmpty(path) || !IsBundleAvailable(path))
                {
                    hasInvalid = true;
                    break;
                }
            }
            if (!hasInvalid) return;
            var filtered = new Il2CppSystem.Collections.Generic.List<ResourceKey>(resources.Count);
            var e2 = enumerable.GetEnumerator();
            while (e2.MoveNext())
            {
                var r = e2.Current;
                if (!ShouldDropResource(r)) filtered.Add(r);
            }
            resources = filtered.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>();
        }

        private static string NormalizeBundleKey(string path)
        {
            return path.Replace('\\', '/').TrimStart('/');
        }

        private static HashSet<string> GetShippedBundles()
        {
            if (!Singleton<IEasyAssets>.Instantiated) return null;
            object assets = Singleton<IEasyAssets>.Instance;
            if (assets == null) return null;
            if (WardrobeIl2CppCompat.SameNative(cachedAssets, assets) && shippedBundles != null)
                return shippedBundles;

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var type = assets.GetType();
                object manifest = AccessTools.Property(type, "Manifest")?.GetValue(assets, null)
                               ?? AccessTools.Field(type, "Manifest")?.GetValue(assets);
                if (manifest != null)
                {
                    var getAll = manifest.GetType().GetMethod("GetAllAssetBundles", Type.EmptyTypes);
                    object rawNames = getAll?.Invoke(manifest, null);
                    if (rawNames is Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray ilNames)
                    {
                        for (int i = 0; i < ilNames.Length; i++)
                            if (!string.IsNullOrEmpty(ilNames[i]))
                                set.Add(NormalizeBundleKey(ilNames[i]));
                    }
                    else
                    if (rawNames is string[] names)
                    {
                        for (int i = 0; i < names.Length; i++)
                            if (!string.IsNullOrEmpty(names[i]))
                                set.Add(NormalizeBundleKey(names[i]));
                    }
                }
                object system = AccessTools.Property(type, "System")?.GetValue(assets, null)
                             ?? AccessTools.Field(type, "System")?.GetValue(assets);
                object nodes = system == null ? null :
                    (AccessTools.Property(system.GetType(), "Nodes")?.GetValue(system, null)
                  ?? AccessTools.Field(system.GetType(), "Nodes")?.GetValue(system));
                if (nodes is IDictionary dict)
                {
                    foreach (object key in dict.Keys)
                        if (key is string s && !string.IsNullOrEmpty(s))
                            set.Add(NormalizeBundleKey(s));
                }
                else if (nodes != null)
                {
                    var keysProp = nodes.GetType().GetProperty("Keys");
                    var keysObj = keysProp?.GetValue(nodes, null);
                    var getEnum = keysObj?.GetType().GetMethod("GetEnumerator", Type.EmptyTypes);
                    var enumerator = getEnum?.Invoke(keysObj, null);
                    if (enumerator != null)
                    {
                        var moveNext = enumerator.GetType().GetMethod("MoveNext", Type.EmptyTypes);
                        var current = enumerator.GetType().GetProperty("Current");
                        if (moveNext != null && current != null)
                        {
                            while (Equals(moveNext.Invoke(enumerator, null), true))
                                if (current.GetValue(enumerator, null) is string s && !string.IsNullOrEmpty(s))
                                    set.Add(NormalizeBundleKey(s));
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (Rendering.Plugin.Log != null)
                    Rendering.Plugin.Log.LogWarning("EasyAssets bundle manifest inspection failed: " + e.GetBaseException().Message);
            }

            if (set.Count > 0)
            {
                cachedAssets = assets;
                shippedBundles = set;
                fallbackCache.Clear();
                return shippedBundles;
            }
            return null;
        }

        internal static bool IsBundleAvailable(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string normalized = NormalizeBundleKey(path);
            var bundles = GetShippedBundles();
            if (bundles != null) return bundles.Contains(normalized);
            string diskPath = Path.Combine(Application.streamingAssetsPath, "Windows", normalized);
            return File.Exists(diskPath);
        }

        private static bool HasValidBundle(CustomizationSolver solver, MongoID id)
        {
            var bundle = solver.GetBundle(id);
            if (bundle == null) return false;
            var path = bundle.path;
            return !string.IsNullOrEmpty(path) && IsBundleAvailable(path);
        }

        private static bool HasValidVoice(CustomizationSolver solver, MongoID id)
        {
            var voice = solver.GetVoice(id);
            return voice != null && !string.IsNullOrEmpty(voice.Name);
        }

        private static bool TryGetFallback(CustomizationSolver solver, EPlayerSide side, EBodyModelPart part, out MongoID result)
        {
            int key = ((int)side << 8) | (int)part;
            if (fallbackCache.TryGetValue(key, out result)) return true;

            bool found = part == EBodyModelPart.Voice
                ? SelectVoiceFallback(solver, side, out result)
                : part == EBodyModelPart.Head
                    ? SelectHeadFallback(solver, side, out result)
                    : SelectClothingFallback(solver, side, part, out result);

            if (found) fallbackCache[key] = result;
            return found;
        }

        private static bool MatchesSide(EPlayerSide[] sides, EPlayerSide desired)
        {
            if (sides == null) return false;
            for (int i = 0; i < sides.Length; i++)
                if (sides[i] == desired) return true;
            return false;
        }

        private static int ScoreClothing(CustomizationClothing item, EPlayerSide desired)
        {
            int score = 0;
            if (item.Prefab.path.IndexOf("nonmesh", StringComparison.OrdinalIgnoreCase) >= 0) score -= 500;
            if (item.Prefab.path.StartsWith("assets/content/", StringComparison.OrdinalIgnoreCase)) score += 100;
            if (!item.IntegratedArmorVest) score += 20;
            if (MatchesSide(item.Side, desired)) score += 10;
            else if (desired == EPlayerSide.Savage && MatchesSide(item.Side, EPlayerSide.Usec)) score += 5;
            else if (MatchesSide(item.Side, EPlayerSide.Usec)) score += 2;
            return score;
        }

        private static bool SelectHeadFallback(CustomizationSolver solver, EPlayerSide side, out MongoID bestId)
        {
            bestId = default;
            if (solver._headTemplates == null) return false;
            int bestScore = -1;
            string bestKey = null;
            foreach (var kv in solver._headTemplates)
            {
                var head = kv.Value;
                if (head == null || head.Prefab == null || !IsBundleAvailable(head.Prefab.path)) continue;
                int score = ScoreClothing(head, side);
                string k = kv.Key.ToString();
                if (score > bestScore || (score == bestScore && string.CompareOrdinal(k, bestKey) < 0))
                {
                    bestScore = score;
                    bestKey = k;
                    bestId = kv.Key;
                }
            }
            return bestScore >= 0;
        }

        private static bool SelectClothingFallback(CustomizationSolver solver, EPlayerSide side, EBodyModelPart part, out MongoID bestId)
        {
            bestId = default;
            if (solver._customizationClothingTemplates == null) return false;
            int bestScore = -1;
            string bestKey = null;
            foreach (var kv in solver._customizationClothingTemplates)
            {
                var item = kv.Value;
                if (item == null || item.BodyPart != part || item.Prefab == null || !IsBundleAvailable(item.Prefab.path)) continue;
                int score = ScoreClothing(item, side);
                string k = kv.Key.ToString();
                if (score > bestScore || (score == bestScore && string.CompareOrdinal(k, bestKey) < 0))
                {
                    bestScore = score;
                    bestKey = k;
                    bestId = kv.Key;
                }
            }
            return bestScore >= 0;
        }

        private static bool SelectVoiceFallback(CustomizationSolver solver, EPlayerSide side, out MongoID bestId)
        {
            bestId = default;
            if (solver._voices == null) return false;
            int bestScore = -1;
            string bestKey = null;
            string preferredPrefix = side == EPlayerSide.Bear ? "Bear_" : side == EPlayerSide.Savage ? "Scav_" : "Usec_";
            foreach (var kv in solver._voices)
            {
                var voice = kv.Value;
                if (voice == null || string.IsNullOrEmpty(voice.Name)) continue;
                int score = 0;
                if (voice.Name.StartsWith(preferredPrefix, StringComparison.OrdinalIgnoreCase)) score += 100;
                else if (voice.Name.StartsWith("Usec_", StringComparison.OrdinalIgnoreCase) ||
                         voice.Name.StartsWith("Bear_", StringComparison.OrdinalIgnoreCase)) score += 50;
                if (MatchesSide(voice.Side, side)) score += 10;
                else if (MatchesSide(voice.Side, EPlayerSide.Usec)) score += 2;
                string k = kv.Key.ToString();
                if (score > bestScore || (score == bestScore && string.CompareOrdinal(k, bestKey) < 0))
                {
                    bestScore = score;
                    bestKey = k;
                    bestId = kv.Key;
                }
            }
            return bestScore >= 0;
        }

        private static void LogReplacement(EBodyModelPart part, string missing, MongoID replacement)
        {
            string notice = part + ":" + missing;
            if (logged.Add(notice) && Rendering.Plugin.Log != null)
                Rendering.Plugin.Log.LogInfo("Substituted missing " + part + " customization " + missing + " with stock template " + replacement + ".");
        }
    }
}
