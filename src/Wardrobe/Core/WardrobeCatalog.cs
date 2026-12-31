using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Gfl2.Destroyer
{
#pragma warning disable 0649
    [Serializable] internal sealed class WardrobeManifest
    {
        public int version;
        public WardrobeCharacter[] characters;
        public Dictionary<string, string> optionalOutfits;
    }
    [Serializable] internal sealed class WardrobeCharacter { public string id,name; public bool selfOnly; public WardrobeSkin[] skins; }
    [Serializable] internal sealed class WardrobeSkin { public string id,name,folder,footwear; public WardrobeGroup[] groups; public WardrobeVariant[] variants; }
    [Serializable] internal sealed class WardrobeGroup { public string name; public WardrobeOption[] options; }
    [Serializable] internal sealed class WardrobeOption { public string id,name; }
    [Serializable] internal sealed class WardrobeVariant { public string id,mesh; public int[] parts; }
#pragma warning restore 0649

    internal sealed class WardrobeChoice
    {
        internal WardrobeCharacter Character;
        internal WardrobeSkin Skin;
        internal WardrobeVariant Variant;
        internal string Id { get { return Character.id + "." + Skin.id + "." + Variant.id; } }
        internal string Display { get { return Character.name + " · " + Skin.name; } }
        internal string DisplayWithParts
        {
            get
            {
                if (Skin?.groups == null || Skin.groups.Length == 0 || Variant?.parts == null) return Display;
                var labels = new List<string>(Skin.groups.Length);
                for (int i = 0; i < Skin.groups.Length && i < Variant.parts.Length; i++)
                {
                    int idx = Variant.parts[i];
                    if (Skin.groups[i]?.options != null && idx >= 0 && idx < Skin.groups[i].options.Length)
                    {
                        string opt = Skin.groups[i].options[idx]?.name;
                        if (!string.IsNullOrEmpty(opt)) labels.Add(opt);
                    }
                }
                return labels.Count > 0 ? Display + " (" + string.Join("/", labels) + ")" : Display;
            }
        }
    }

    // Only manifest entries whose asset files physically exist on disk are loaded.
    // Missing/uninstalled optional character or enemy packs are skipped cleanly for true modularity.
    internal sealed class WardrobeCatalog : IDisposable
    {
        internal readonly WardrobeManifest Manifest;
        internal readonly string Root;
        private readonly Dictionary<string, WardrobeChoice> choices = new Dictionary<string, WardrobeChoice>(StringComparer.Ordinal);
        private readonly Dictionary<string, WardrobeChoice> optionalOutfits = new Dictionary<string, WardrobeChoice>(StringComparer.Ordinal);
        private readonly Dictionary<string, AppearancePack> packs = new Dictionary<string, AppearancePack>(StringComparer.Ordinal);
        private readonly Dictionary<string, AppearancePack> materialOwners = new Dictionary<string, AppearancePack>(StringComparer.OrdinalIgnoreCase);
        private readonly List<AppearancePack> menuLruOwners = new List<AppearancePack>(4);
        private readonly List<WardrobeCharacter> playableCharacters = new List<WardrobeCharacter>();
        internal bool OriginalShaders = true;
        internal Func<string, bool> IsSelfSkinDirectory;
        private readonly HashSet<AppearancePack> pinnedOwnerScratch = new HashSet<AppearancePack>();

        internal IReadOnlyList<WardrobeCharacter> PlayableCharacters { get { return playableCharacters; } }
        internal int PackCount { get { return packs.Count; } }
        internal int MaterialOwnerCount { get { return materialOwners.Count; } }

        internal WardrobeCatalog(string root)
        {
            Root = Path.GetFullPath(root);
            string manifestPath = Path.Combine(Root, "wardrobe.json");
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException("Wardrobe manifest not found.", manifestPath);

            var raw = Newtonsoft.Json.JsonConvert.DeserializeObject<WardrobeManifest>(File.ReadAllText(manifestPath));
            if (raw == null || raw.version != 1 || raw.characters == null)
                throw new InvalidDataException("Invalid wardrobe catalog.");

            var validCharacters = new List<WardrobeCharacter>(raw.characters.Length);
            var failedKeys = new List<string>();
            int skippedMissing = 0;

            foreach (var character in raw.characters)
            {
                if (character == null || string.IsNullOrEmpty(character.id) || character.skins == null)
                {
                    failedKeys.Add(character?.id ?? "<null-char>");
                    continue;
                }
                var validSkins = new List<WardrobeSkin>(character.skins.Length);
                foreach (var skin in character.skins)
                {
                    if (skin == null || string.IsNullOrEmpty(skin.id) || string.IsNullOrEmpty(skin.folder) || skin.variants == null)
                    {
                        failedKeys.Add(character.id + "." + (skin?.id ?? "<null-skin>"));
                        continue;
                    }

                    string folderPath;
                    try { folderPath = ResolvePath(skin.folder); }
                    catch { failedKeys.Add(character.id + "." + skin.id); continue; }
                    if (!Directory.Exists(folderPath))
                    {
                        skippedMissing++;
                        continue;
                    }

                    int groupCount = skin.groups?.Length ?? 0;
                    var validVariants = new List<WardrobeVariant>(skin.variants.Length);
                    foreach (var variant in skin.variants)
                    {
                        if (variant == null || string.IsNullOrEmpty(variant.id) || string.IsNullOrEmpty(variant.mesh))
                        {
                            failedKeys.Add(character.id + "." + skin.id + "." + (variant?.id ?? "<null-var>"));
                            continue;
                        }
                        if (variant.parts == null || variant.parts.Length != groupCount)
                        {
                            failedKeys.Add(character.id + "." + skin.id + "." + variant.id);
                            continue;
                        }
                        bool partsValid = true;
                        for (int i = 0; i < variant.parts.Length; i++)
                        {
                            if (skin.groups[i]?.options == null || variant.parts[i] < 0 || variant.parts[i] >= skin.groups[i].options.Length)
                            {
                                partsValid = false;
                                break;
                            }
                        }
                        if (!partsValid)
                        {
                            failedKeys.Add(character.id + "." + skin.id + "." + variant.id);
                            continue;
                        }

                        string meshPath;
                        try { meshPath = ResolvePath(Path.Combine(skin.folder, variant.mesh)); }
                        catch { failedKeys.Add(character.id + "." + skin.id + "." + variant.id); continue; }
                        if (!File.Exists(meshPath) && !SkinMeshPack.HasVariant(folderPath, variant.mesh))
                        {
                            skippedMissing++;
                            continue;
                        }

                        var choice = new WardrobeChoice { Character = character, Skin = skin, Variant = variant };
                        if (!IsChoiceId(choice.Id))
                        {
                            failedKeys.Add(choice.Id);
                            continue;
                        }
                        if (choices.ContainsKey(choice.Id)) continue;

                        choices.Add(choice.Id, choice);
                        validVariants.Add(variant);
                    }

                    if (validVariants.Count > 0)
                    {
                        skin.variants = validVariants.ToArray();
                        validSkins.Add(skin);
                    }
                }

                if (validSkins.Count > 0)
                {
                    character.skins = validSkins.ToArray();
                    validCharacters.Add(character);
                    if (!IsEnemyCharacter(character))
                        playableCharacters.Add(character);
                }
            }

            if (choices.Count == 0)
                throw new InvalidDataException("No installed wardrobe appearances were found on disk.");

            if (skippedMissing > 0 && Rendering.Plugin.Log != null)
                Rendering.Plugin.Log.LogInfo("Modular wardrobe scan: skipped " + skippedMissing + " uninstalled optional appearance entries.");

            raw.characters = validCharacters.ToArray();
            Manifest = raw;
            // Resolve aliases only after scanning the whole wardrobe. A later pack
            // can then restore the exact saved ID without a settings migration.
            if (raw.optionalOutfits != null)
            {
                foreach (var mapping in raw.optionalOutfits)
                {
                    var id = mapping.Key;
                    if (!IsChoiceId(id) || choices.ContainsKey(id) ||
                        string.IsNullOrEmpty(mapping.Value) || !choices.TryGetValue(mapping.Value, out var target) ||
                        target.Skin.id != "base" || IsEnemyChoice(target) ||
                        !id.StartsWith(target.Character.id + ".", StringComparison.Ordinal)) continue;
                    // A choice has exactly two components after the character ID.
                    // Never resolve an alias through another alias or a longer character ID.
                    int skinStart = target.Character.id.Length + 1;
                    int separator = id.IndexOf('.', skinStart);
                    if (separator <= skinStart || separator == id.Length - 1 ||
                        id.IndexOf('.', separator + 1) >= 0) continue;
                    optionalOutfits.Add(id, target);
                }
            }
            if (Rendering.Plugin.Log != null)
            {
                int friendlySkins = playableCharacters.Sum(c => c.skins?.Length ?? 0);
                int enemyGroups = validCharacters.Count - playableCharacters.Count;
                int enemySkins = validCharacters.Where(IsEnemyCharacter).Sum(c => c.skins?.Length ?? 0);
                string failedSummary = failedKeys.Count == 0
                    ? "none"
                    : string.Join(", ", failedKeys.Take(10)) + (failedKeys.Count > 10 ? $" (+{failedKeys.Count - 10} more)" : "");
                Rendering.Plugin.Log.LogInfo(
                    $"[GFL2-CatalogAudit] path={manifestPath} version={raw.version} groups={validCharacters.Count} " +
                    $"(playable={playableCharacters.Count}, skins={friendlySkins}; enemy={enemyGroups}, skins={enemySkins}) " +
                    $"choices={choices.Count} skippedMissing={skippedMissing} failedKeys={failedKeys.Count} [{failedSummary}]");
            }
        }

        private string ResolvePath(string relative)
        {
            var path = Path.GetFullPath(Path.Combine(Root, relative ?? ""));
            if (path != Root && !path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Asset path escapes the wardrobe.");
            return path;
        }

        private static bool IsChoiceId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.Length <= 96 &&
                id.All(c => (c < 128 && char.IsLetterOrDigit(c)) || c == '.' || c == '_' || c == '-');
        }

        internal WardrobeChoice Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (choices.TryGetValue(id, out var value)) return value;
            if (optionalOutfits.TryGetValue(id, out value)) return value;
            const string tactical = "gfl2.commandermale.cn29186.tactical";
            if (id == AppearanceSync.ModelId) id = "gfl2.destroyer.cn29186.base.default";
            else if (id == tactical + ".glasses") id = "gfl2.commandermale.cn29186.base.glasses";
            else if (id == tactical || (id.StartsWith(tactical + ".", StringComparison.Ordinal) &&
                id.Length > tactical.Length + 1 && id.IndexOf('.', tactical.Length + 1) < 0 && IsChoiceId(id)))
                id = "gfl2.commandermale.cn29186.base.default";
            else return null;
            return choices.TryGetValue(id, out value) ? value : null;
        }

        internal WardrobeChoice FindPlayable(string id)
        {
            var c = Find(id);
            return c != null && !IsEnemyChoice(c) ? c : null;
        }

        internal WardrobeChoice FindNonSelfPlayable(string id)
        {
            var c = FindPlayable(id);
            return c != null && !c.Character.selfOnly ? c : null;
        }

        internal static bool IsEnemyCharacter(WardrobeCharacter character)
        {
            if (character == null) return false;
            if (!string.IsNullOrEmpty(character.id) && character.id.StartsWith("gfl2.enemy.", StringComparison.OrdinalIgnoreCase))
                return true;
            if (character.skins != null && character.skins.Length > 0)
            {
                string folder = character.skins[0]?.folder;
                if (!string.IsNullOrEmpty(folder) && (folder.StartsWith("Enemies/", StringComparison.OrdinalIgnoreCase) || folder.StartsWith("Enemies\\", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            return false;
        }

        internal static bool IsEnemyChoice(WardrobeChoice choice) { return choice != null && IsEnemyCharacter(choice.Character); }

        internal static string DescribeFootwear(string footwear)
        {
            if (string.IsNullOrEmpty(footwear)) return "随衣装默认";
            string fromProfile = CharacterAudio.TryDescribeFootwearProfile(footwear);
            if (!string.IsNullOrEmpty(fromProfile)) return fromProfile;
            switch (footwear)
            {
                case "Heels": return "高跟鞋";
                case "LowHeels": return "低跟鞋";
                case "Boots": return "常规靴";
                case "Boots_Heavy": return "重型战靴";
                case "Bare": return "赤足 / 光脚";
                case "Ceramics": return "陶瓷义体足";
                case "Voymastina": return "重装义体足";
                case "Sneakers": return "运动鞋";
                case "Enemy_Mech_Heavy": return "重型双足机甲";
                case "Enemy_Merc_Heavy": return "重装佣兵靴";
                case "Enemy_Android_Tactical": return "装甲机械步兵";
                case "Enemy_Android_Blade": return "反关节刀锋机械足";
                case "Enemy_Infected_Bare": return "赤足感染体";
                case "Enemy_Marionette_Peg": return "陶瓷锥形桩足";
                case "Enemy_ELID_Heavy": return "重型变异巨兽";
                case "Enemy_Mascot_Soft": return "吉祥物软足";
                default: return footwear;
            }
        }

        internal WardrobeChoice First { get { return choices.Values.First(); } }
        internal WardrobeChoice FirstPlayable
        {
            get
            {
                return choices.Values.FirstOrDefault(c => !IsEnemyChoice(c) && !c.Character.selfOnly)
                    ?? choices.Values.FirstOrDefault(c => !IsEnemyChoice(c))
                    ?? choices.Values.First();
            }
        }
        internal int PlayableCharacterCount { get { return playableCharacters.Count; } }
        internal int NonSelfPlayableCharacterCount { get { return playableCharacters.Count(c => !c.selfOnly); } }
        internal int LoadedPackCount { get { return packs.Count; } }

        internal bool TryGetLoaded(string id, out AppearancePack pack)
        {
            pack = null;
            var choice = Find(id);
            return choice != null && packs.TryGetValue(choice.Id, out pack);
        }

        internal bool TryGetSkinDirectory(string id, out string directory)
        {
            directory = null;
            var choice = Find(id);
            if (choice?.Skin == null || string.IsNullOrEmpty(choice.Skin.folder)) return false;
            directory = ResolvePath(choice.Skin.folder);
            return true;
        }

        internal void Prefetch(string id)
        {
            PrefetchDistinct(id, null);
        }

        internal bool PrefetchDistinct(string id, HashSet<string> requested)
        {
            var choice = Find(id);
            if (choice == null || packs.ContainsKey(choice.Id)) return false;
            string directory = ResolvePath(choice.Skin.folder);
            if (requested != null && requested.Contains(directory)) return false;
            string meshPath = ResolvePath(Path.Combine(choice.Skin.folder, choice.Variant.mesh));
            if (File.Exists(meshPath)) return false;
            if (requested != null && !File.Exists(Path.Combine(directory, SkinMeshPack.FileName))) return false;
            requested?.Add(directory);
            SkinMeshPack.PrefetchAsync(directory);
            return true;
        }

        internal AppearancePack Get(string id)
        {
            var choice = Find(id);
            if (choice == null) return null;
            id = choice.Id;
            if (packs.TryGetValue(id, out var pack)) return pack;
            string directory = ResolvePath(choice.Skin.folder);
            materialOwners.TryGetValue(directory, out var owner);
            bool isEnemy = IsEnemyChoice(choice);
            int maxEdge = isEnemy
                ? Rendering.NativeLibrary.EnemyColorMaxEdge
                : (IsSelfSkinDirectory != null && IsSelfSkinDirectory(directory)
                    ? Rendering.NativeLibrary.SelfColorMaxEdge
                    : Rendering.NativeLibrary.EscortColorMaxEdge);
            pack = new AppearancePack(directory, ResolvePath(Path.Combine(choice.Skin.folder, choice.Variant.mesh)), owner, Root, isEnemy)
            {
                PresentationVariant = choice.Variant.id,
                EnableOriginalShaders = OriginalShaders,
                ColorMaxEdgeOverride = maxEdge
            };
            if (owner == null) materialOwners.Add(directory, pack);
            packs.Add(id, pack);
            return pack;
        }

        // Keep only geometry currently bound to actors. One material owner per active skin;
        // inactive owners stay just until the next sweep so swaps never unload a live renderer.
        internal void Retain(HashSet<AppearancePack> used, bool keepMenuLru = false, HashSet<string> pinnedChoiceIds = null)
        {
            pinnedOwnerScratch.Clear();
            if (pinnedChoiceIds != null && pinnedChoiceIds.Count > 0)
            {
                foreach (var cid in pinnedChoiceIds)
                {
                    if (string.IsNullOrEmpty(cid)) continue;
                    var choice = Find(cid);
                    if (choice == null) continue;
                    string dir = ResolvePath(choice.Skin.folder);
                    if (materialOwners.TryGetValue(dir, out var pinnedOwner) && pinnedOwner != null)
                        pinnedOwnerScratch.Add(pinnedOwner);
                }
            }
            if (!keepMenuLru)
            {
                menuLruOwners.Clear();
            }
            else
            {
                foreach (var u in used)
                {
                    if (u?.MaterialOwner == null) continue;
                    menuLruOwners.Remove(u.MaterialOwner);
                    menuLruOwners.Add(u.MaterialOwner);
                }
                int lruCap = WardrobeUI.Current != null && WardrobeUI.Current.IsOpen ? 6 : 3;
                while (menuLruOwners.Count > lruCap) menuLruOwners.RemoveAt(0);
            }
            foreach (var pair in packs.ToArray())
            {
                if (!used.Contains(pair.Value) && !materialOwners.Values.Contains(pair.Value) &&
                    !(pair.Value?.MaterialOwner != null && pinnedOwnerScratch.Contains(pair.Value.MaterialOwner)))
                {
                    pair.Value.Dispose();
                    packs.Remove(pair.Key);
                }
            }
            foreach (var pair in materialOwners.ToArray())
            {
                var owner = pair.Value;
                if (packs.Values.Any(p => used.Contains(p) && p.MaterialOwner == owner)) continue;
                if (pinnedOwnerScratch.Contains(owner)) continue;
                if (keepMenuLru && menuLruOwners.Contains(owner)) continue;
                if (owner != null && owner.HasExternalNativeReferences()) continue;
                menuLruOwners.Remove(owner);
                foreach (var match in packs.Where(p => p.Value.MaterialOwner == owner).ToArray())
                {
                    if (match.Value != owner) match.Value.Dispose();
                    packs.Remove(match.Key);
                }
                owner.Dispose();
                materialOwners.Remove(pair.Key);
            }
            pinnedOwnerScratch.Clear();
        }

        public void Dispose()
        {
            menuLruOwners.Clear();
            foreach (var pack in packs.Values) if (pack.MaterialOwner != pack) pack.Dispose();
            foreach (var owner in materialOwners.Values) owner.Dispose();
            packs.Clear();
            materialOwners.Clear();
            SkinMeshPack.PruneCache();
            Rendering.NativeLibrary.ShutdownShared();
            BundleLease.ShutdownPinned();
        }
    }
}
