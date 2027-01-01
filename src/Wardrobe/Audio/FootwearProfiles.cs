using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal sealed partial class CharacterAudio
    {
        [Serializable] private sealed class FootwearProfilesFile
        {
            public int version;
            public FootwearProfile[] profiles;
        }

        [Serializable] private sealed class FootwearProfile
        {
            public string id, label, parent, personalStyle;
            public float volumeOffsetDb, enemyBiasDb;
        }

        private readonly Dictionary<string, FootwearProfile> footwearProfiles = new(StringComparer.OrdinalIgnoreCase);

        private void LoadFootwearProfiles()
        {
            footwearProfiles.Clear();
            RegisterDefaultProfile("Boots", "常规靴", null, "Boots", 0.0f, 0.0f);
            RegisterDefaultProfile("Heels", "高跟鞋", "Boots", "Heels", -0.6f, 0.0f);
            RegisterDefaultProfile("Boots_Heavy", "重型战靴", "Boots", "Boots_Heavy", 2.2f, 0.4f);
            RegisterDefaultProfile("Bare", "赤足 / 光脚", "Boots", "Bare", -2.2f, -0.6f);
            RegisterDefaultProfile("Ceramics", "陶瓷义体足", "Boots", "Ceramics", -0.8f, 0.0f);
            RegisterDefaultProfile("Enemy_Mech_Heavy", "重型双足机甲", "Boots_Heavy", "Boots_Heavy", 2.8f, 2.0f);
            RegisterDefaultProfile("Enemy_Merc_Heavy", "重装佣兵靴", "Boots_Heavy", "Boots_Heavy", 1.6f, 0.8f);
            RegisterDefaultProfile("Enemy_Android_Tactical", "装甲机械步兵", "Boots_Heavy", "Boots_Heavy", 1.4f, 0.8f);
            RegisterDefaultProfile("Enemy_Android_Blade", "反关节刀锋机械足", "Ceramics", "Ceramics", 0.2f, 0.6f);
            RegisterDefaultProfile("Enemy_Infected_Bare", "赤足感染体", "Bare", "Bare", -1.6f, -0.5f);
            RegisterDefaultProfile("Enemy_Marionette_Peg", "陶瓷锥形桩足", "Ceramics", "Ceramics", -0.4f, 0.3f);
            RegisterDefaultProfile("Enemy_ELID_Heavy", "重型变异巨兽", "Boots_Heavy", "Boots_Heavy", 3.0f, 2.2f);
            RegisterDefaultProfile("Enemy_Mascot_Soft", "吉祥物软足", "Bare", "Bare", -2.8f, -1.5f);

            try
            {
                string path = Path.Combine(root, "footwear-profiles.json");
                if (!File.Exists(path)) return;
                var file = Newtonsoft.Json.JsonConvert.DeserializeObject<FootwearProfilesFile>(File.ReadAllText(path));
                if (file?.version != 1 || file.profiles == null) return;
                for (int i = 0; i < file.profiles.Length; i++)
                {
                    var p = file.profiles[i];
                    if (p == null || string.IsNullOrWhiteSpace(p.id) ||
                        float.IsNaN(p.volumeOffsetDb) || float.IsInfinity(p.volumeOffsetDb) ||
                        float.IsNaN(p.enemyBiasDb) || float.IsInfinity(p.enemyBiasDb)) continue;
                    footwearProfiles[p.id] = p;
                }
                Rendering.Plugin.Log?.LogInfo("[GFL2-Audio] Loaded " + footwearProfiles.Count + " footwear profiles.");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Audio] footwear-profiles.json load skipped: " + e.Message);
            }
        }

        private void RegisterDefaultProfile(string id, string label, string parent, string personalStyle, float volumeOffsetDb, float enemyBiasDb)
        {
            footwearProfiles[id] = new FootwearProfile
            {
                id = id,
                label = label,
                parent = parent,
                personalStyle = personalStyle,
                volumeOffsetDb = volumeOffsetDb,
                enemyBiasDb = enemyBiasDb
            };
        }

        internal static string TryDescribeFootwearProfile(string footwear)
        {
            var self = active;
            if (self == null || string.IsNullOrEmpty(footwear)) return null;
            if (!self.footwearProfiles.TryGetValue(footwear, out var p) || string.IsNullOrEmpty(p.label)) return null;
            if (!ExiliumLanguage.Active) return p.label;
            return p.label switch
            {
                "常规靴" => "Boots",
                "高跟鞋" => "High heels",
                "重型战靴" => "Heavy boots",
                "赤足 / 光脚" => "Bare feet",
                "陶瓷义体足" => "Ceramic prosthetic feet",
                "重型双足机甲" => "Heavy bipedal mech",
                "重装佣兵靴" => "Heavy mercenary boots",
                "装甲机械步兵" => "Armored mechanical infantry",
                "反关节刀锋机械足" => "Reverse-jointed blade feet",
                "赤足感染体" => "Barefoot infected",
                "陶瓷锥形桩足" => "Ceramic peg feet",
                "重型变异巨兽" => "Heavy mutant",
                "吉祥物软足" => "Soft mascot paws",
                _ => ExiliumLanguage.Display(p.label)
            };
        }

        private string ResolvePersonalStyleName(string footwear)
        {
            string cur = footwear;
            for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(cur); depth++)
            {
                if (footwearProfiles.TryGetValue(cur, out var p) && p != null)
                {
                    if (!string.IsNullOrEmpty(p.personalStyle)) return p.personalStyle;
                    cur = p.parent;
                }
                else return cur;
            }
            return "Boots";
        }

        private float GetFootwearVolumeOffsetDb(string footwear)
        {
            if (!string.IsNullOrEmpty(footwear) && footwearProfiles.TryGetValue(footwear, out var p) && p != null)
                return p.volumeOffsetDb;
            return 0f;
        }

        private float GetEnemyBiasDb(string footwear)
        {
            if (!string.IsNullOrEmpty(footwear) && footwearProfiles.TryGetValue(footwear, out var p) && p != null)
                return p.enemyBiasDb;
            return 0.0f;
        }

        private StepSet ResolveStepBucketSingle(string footwear, string s1, string s2, string s3, string gait, string gaitFallback)
        {
            var found = FindStepBucket(footwear, s1, gait);
            if (found != null) return found;
            if (!string.IsNullOrEmpty(s2))
            {
                found = FindStepBucket(footwear, s2, gait);
                if (found != null) return found;
            }
            if (!string.IsNullOrEmpty(s3))
            {
                found = FindStepBucket(footwear, s3, gait);
                if (found != null) return found;
            }
            if (!string.IsNullOrEmpty(gaitFallback))
            {
                found = FindStepBucket(footwear, s1, gaitFallback);
                if (found != null) return found;
                if (!string.IsNullOrEmpty(s2))
                {
                    found = FindStepBucket(footwear, s2, gaitFallback);
                    if (found != null) return found;
                }
                if (!string.IsNullOrEmpty(s3))
                {
                    found = FindStepBucket(footwear, s3, gaitFallback);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private StepSet ResolveStepBucketWithFallback(string footwear, string s1, string s2, string s3, string gait, string gaitFallback)
        {
            string cur = footwear;
            for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(cur); depth++)
            {
                var found = ResolveStepBucketSingle(cur, s1, s2, s3, gait, gaitFallback);
                if (found != null) return found;
                if (footwearProfiles.TryGetValue(cur, out var prof) && prof != null && !string.IsNullOrEmpty(prof.parent) &&
                    !string.Equals(prof.parent, cur, StringComparison.OrdinalIgnoreCase))
                    cur = prof.parent;
                else break;
            }
            // Missing outdoor takes must keep native material cues. A hard tile
            // is an especially misleading substitute for grass or snow.
            if (s1 == "Grass" || s1 == "Dirt" || s1 == "Snow" || s1 == "Water" || s1 == "StoneSmall")
                return null;
            cur = footwear;
            for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(cur); depth++)
            {
                var found = FindStepBucket(cur, "Tiles", gait) ??
                            (!string.IsNullOrEmpty(gaitFallback) ? FindStepBucket(cur, "Tiles", gaitFallback) : null);
                if (found != null) return found;
                if (footwearProfiles.TryGetValue(cur, out var prof) && prof != null && !string.IsNullOrEmpty(prof.parent) &&
                    !string.Equals(prof.parent, cur, StringComparison.OrdinalIgnoreCase))
                    cur = prof.parent;
                else break;
            }
            return FindStepBucket("Boots", "Tiles", gait) ??
                   (!string.IsNullOrEmpty(gaitFallback) ? FindStepBucket("Boots", "Tiles", gaitFallback) : null);
        }

        private static void ResolveStepSurface(string ground, bool winter, bool wet,
            out string s1, out string s2, out string s3)
        {
            s2 = s3 = null;
            if (ground == "Snow")
            {
                s1 = "Snow"; s2 = "Dirt";
            }
            else if (winter && ground == "Puddle")
            {
                s1 = "Ice"; s2 = "Tiles";
            }
            else if (wet && (ground == "Concrete" || ground == "Asphalt" || ground == "Tile" || ground == "Slate"))
            {
                s1 = "WetConcrete"; s2 = "Tiles";
            }
            else if (wet && (ground == "Metal" || ground == "MetalThin" || ground == "GarbageMetal"))
            {
                s1 = "WetMetal";
                s2 = ground == "GarbageMetal" ? "MetalRust" : (ground == "Metal" ? "MetalSolid" : "Metal");
                s3 = "Metal";
            }
            else
            {
                switch (ground)
                {
                    case "Concrete":
                    case "Tile":
                    case "WholeGlass":
                        s1 = "Tiles"; break;
                    case "Asphalt":
                    case "Slate":
                        s1 = "Tiles"; s2 = "StoneSmall"; break;
                    case "Plastic":
                        s1 = "Tiles"; s2 = "Wood"; break;
                    case "Metal":
                        s1 = "MetalSolid"; s2 = "Metal"; break;
                    case "MetalThin":
                        s1 = "Metal"; s2 = "MetalSolid"; break;
                    case "GarbageMetal":
                        s1 = "MetalRust"; s2 = "Metal"; break;
                    case "Wood":
                    case "WoodThick":
                    case "WoodThin":
                        s1 = "Wood"; s2 = "Tiles"; break;
                    case "Soil":
                        s1 = "Dirt"; break;
                    case "Grass":
                        s1 = "Grass"; s2 = "Dirt"; break;
                    case "Gravel":
                    case "Garbage":
                        s1 = "StoneSmall"; s2 = "Dirt"; break;
                    case "Glass":
                        s1 = "Glass"; s2 = "Tiles"; break;
                    case "Puddle":
                        s1 = "Water"; s2 = "WetConcrete"; s3 = "Tiles"; break;
                    case "Swamp":
                        s1 = "Water"; s2 = "WetConcrete"; s3 = "Dirt"; break;
                    default:
                        s1 = "Tiles"; break;
                }
            }
        }

        private static bool IsWinterSnowTakeoverSurface(string ground)
        {
            switch (ground)
            {
                case "Snow":
                case "Concrete":
                case "Asphalt":
                case "Tile":
                case "Slate":
                case "Plastic":
                case "Soil":
                case "Grass":
                case "Gravel":
                case "Wood":
                case "WoodThick":
                case "WoodThin":
                case "Garbage":
                    return true;
                default:
                    return false;
            }
        }

    }
}
