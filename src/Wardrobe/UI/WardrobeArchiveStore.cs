using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

#pragma warning disable 0649
namespace Gfl2.Destroyer
{
    [Serializable]
    internal sealed class CharacterArchiveEntry
    {
        public string id = "";
        public string camp = "";
        public string campLogo = "camp_elmo";
        public string weapon = "";
        public string cv = "";
        public string address = "";
        public string persona = "";
        public string bio = "";
        public string greeting = "";
    }

    [Serializable]
    internal sealed class CharacterArchiveCatalog
    {
        public int version = 1;
        public CharacterArchiveEntry[] entries;
    }

    internal static class WardrobeArchiveStore
    {
        private static readonly Dictionary<string, CharacterArchiveEntry> ById =
            new Dictionary<string, CharacterArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        private static bool loaded;
        private static string loadedRoot;

        internal static CharacterArchiveEntry Get(string rootDir, WardrobeCharacter character)
        {
            EnsureLoaded(rootDir);
            string id = character?.id ?? "";
            if (!string.IsNullOrEmpty(id) && ById.TryGetValue(id, out var found) && found != null)
                return found;

            bool isEnemy = WardrobeCatalog.IsEnemyCharacter(character);
            return new CharacterArchiveEntry
            {
                id = id,
                camp = isEnemy ? "战区敌对武装" : "艾莫号战术小队",
                campLogo = isEnemy ? "camp_varjager" : "camp_elmo",
                weapon = isEnemy ? "战区制式火器" : EchelonSettings.DescribeDollSignature(id).GunLabel,
                cv = isEnemy ? "战区无线电通讯" : "少前2原版日配",
                address = isEnemy ? "敌对目标" : "指挥官",
                persona = isEnemy ? "艾莫号战术数据库已归档敌方作战单位。" : "登记于艾莫号整备室的精英战术人形。",
                bio = isEnemy
                    ? "活跃于塔科夫封锁区的敌对作战人员，交战时请注意掩体协同与火力压制。"
                    : "已完成心智云图校准与素体整备，随时可响应指挥官的外勤部署指令。",
                greeting = isEnemy
                    ? "「【索敌通报】侦测到前方敌对武装反应。」"
                    : "「整备完毕，随时听候您的差遣，指挥官。」"
            };
        }

        private static void EnsureLoaded(string rootDir)
        {
            if (loaded && string.Equals(loadedRoot, rootDir, StringComparison.OrdinalIgnoreCase))
                return;
            loaded = true;
            loadedRoot = rootDir ?? "";
            ById.Clear();
            if (string.IsNullOrEmpty(rootDir)) return;

            try
            {
                string path = Path.Combine(rootDir, "WardrobeUI", "character-archives.json");
                if (!File.Exists(path)) return;
                var doc = JsonConvert.DeserializeObject<CharacterArchiveCatalog>(File.ReadAllText(path));
                if (doc?.entries == null) return;
                for (int i = 0; i < doc.entries.Length; i++)
                {
                    var e = doc.entries[i];
                    if (e != null && !string.IsNullOrEmpty(e.id))
                        ById[e.id] = e;
                }
            }
            catch (Exception ex)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Refit] Could not read character-archives.json: " + ex.Message);
            }
        }
    }
}
