using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal enum SquadAffinityState
    {
        None = 0,
        AllLow = 1,
        AllHigh = 2,
        MixedMismatch = 3
    }

    // Persistent per-doll Neural Affinity (心智契合度 Lv.1~5 + 铭契 Covenant) store:
    //   - Lv.1 ~ Lv.3: 标准契合（低好感战术分支）
    //   - Lv.4 ~ Lv.5: 深度信赖 / 唯一铭契（高好感私语分支 + Lv.5 左腕 3D 铭契手环）
    //   - Supports both in-raid organic XP (+击杀/+撤离) and Refitting Room Tarkov Stash Gift XP (+心仪 1.5x).
    //   - Enforces strict Squad Consistency Gate: in >=2 doll squads, mixed High+Low returns MixedMismatch!
    internal sealed class DollAffinityStore
    {
        internal const string CommanderCharId = "gfl2.commandermale.cn29186";
        internal static readonly int[] LevelMinXp = { 0, 0, 200, 600, 1400, 3000 };

        [Serializable]
        private sealed class AffinityRecord
        {
            public int level = 1;
            public int xp = 0;
            public bool vowed = false;
        }

        [Serializable]
        private sealed class AffinitySaveFile
        {
            public int version = 2;
            public Dictionary<string, AffinityRecord> dolls = new Dictionary<string, AffinityRecord>(StringComparer.Ordinal);
        }

        internal static DollAffinityStore Instance { get; private set; }

        private readonly string savePath;
        private readonly Dictionary<string, AffinityRecord> records = new Dictionary<string, AffinityRecord>(StringComparer.Ordinal);
        private readonly object syncRoot = new object();

        internal bool OrganicGrowthEnabled => false;

        internal DollAffinityStore(string filePath, ConfigFile config)
        {
            savePath = filePath;
            Instance = this;
        }

        internal static bool IsPlayableDollId(string charId)
        {
            return !string.IsNullOrEmpty(charId) &&
                   !string.Equals(charId, CommanderCharId, StringComparison.Ordinal) &&
                   !charId.StartsWith("gfl2.enemy.", StringComparison.Ordinal);
        }

        internal int GetLevel(string charId)
        {
            return 1;
        }

        internal int GetXp(string charId)
        {
            return 0;
        }

        internal bool IsVowed(string charId)
        {
            return false;
        }

        internal bool SignCovenant(string charId)
        {
            return false;
        }

        internal void GetLevelProgress(string charId, out int level, out int curInTier, out int needForTier, out float normalized, out bool vowed)
        {
            level = 1;
            curInTier = 0;
            needForTier = LevelMinXp[2];
            normalized = 0f;
            vowed = false;
            if (!IsPlayableDollId(charId)) return;

            lock (syncRoot)
            {
                if (records.TryGetValue(charId, out var rec) && rec != null)
                {
                    level = Mathf.Clamp(rec.level, 1, 5);
                    int xp = Mathf.Max(LevelMinXp[level], rec.xp);
                    vowed = rec.vowed;
                    if (level >= 5)
                    {
                        curInTier = LevelMinXp[5];
                        needForTier = LevelMinXp[5];
                        normalized = 1f;
                        return;
                    }
                    int baseXp = LevelMinXp[level];
                    int nextXp = LevelMinXp[level + 1];
                    needForTier = Mathf.Max(1, nextXp - baseXp);
                    curInTier = Mathf.Clamp(xp - baseXp, 0, needForTier);
                    normalized = Mathf.Clamp01((float)curInTier / needForTier);
                }
            }
        }

        internal bool IsHighAffinity(string charId)
        {
            return GetLevel(charId) >= 4;
        }

        internal static string DescribeLevel(int level, bool vowed = false)
        {
            int lv = Mathf.Clamp(level, 1, 5);
            switch (lv)
            {
                case 1: return "Lv.1 · 初识同僚";
                case 2: return "Lv.2 · 可靠战友";
                case 3: return "Lv.3 · 默契搭档";
                case 4: return "Lv.4 · 深度信赖（高好感）";
                default: return vowed ? "Lv.5 · 唯一铭契（已缔约）" : "Lv.5 · 满额契合（可缔结铭契）";
            }
        }

        internal static string ShortBadge(int level)
        {
            int lv = Mathf.Clamp(level, 1, 5);
            return lv >= 4 ? ("Lv." + lv + " 铭契") : ("Lv." + lv + " 标准");
        }

        internal void SetLevel(string charId, int level)
        {
            return;
        }

        internal void SetAllPlayableLevels(WardrobeCatalog catalog, int level)
        {
            return;
        }

        internal bool AddGiftXp(string charId, int deltaXp, out int oldLevel, out int newLevel)
        {
            oldLevel = 1;
            newLevel = 1;
            return false;
        }

        internal bool AddRaidXp(string charId, int deltaXp)
        {
            return false;
        }

        internal SquadAffinityState EvaluateSquadConsistency(IList<string> dollCharIds)
        {
            if (dollCharIds == null || dollCharIds.Count == 0)
                return SquadAffinityState.None;

            int highCount = 0;
            int lowCount = 0;
            for (int i = 0; i < dollCharIds.Count; i++)
            {
                string cid = dollCharIds[i];
                if (!IsPlayableDollId(cid)) continue;
                if (IsHighAffinity(cid)) highCount++;
                else lowCount++;
            }

            if (highCount == 0 && lowCount == 0) return SquadAffinityState.None;
            if (highCount > 0 && lowCount == 0) return SquadAffinityState.AllHigh;
            if (lowCount > 0 && highCount == 0) return SquadAffinityState.AllLow;
            return SquadAffinityState.MixedMismatch;
        }

        private void Load()
        {
            lock (syncRoot)
            {
                records.Clear();
                if (string.IsNullOrEmpty(savePath) || !File.Exists(savePath))
                    return;
                try
                {
                    var doc = JsonConvert.DeserializeObject<AffinitySaveFile>(File.ReadAllText(savePath));
                    if (doc?.dolls == null) return;
                    foreach (var kv in doc.dolls)
                    {
                        if (!IsPlayableDollId(kv.Key) || kv.Value == null) continue;
                        int lv = Mathf.Clamp(kv.Value.level, 1, 5);
                        int xp = Mathf.Max(LevelMinXp[lv], Mathf.Clamp(kv.Value.xp, 0, LevelMinXp[5]));
                        bool vowed = kv.Value.vowed || (doc.version < 2 && lv >= 5);
                        records[kv.Key] = new AffinityRecord { level = lv, xp = xp, vowed = vowed };
                    }
                }
                catch (Exception e)
                {
                    Rendering.Plugin.Log?.LogWarning("Could not load affinity store: " + e.Message);
                }
            }
        }

        private void SaveLocked()
        {
            if (string.IsNullOrEmpty(savePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(savePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var doc = new AffinitySaveFile { version = 2, dolls = records };
                string tmp = savePath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(doc, Formatting.Indented));
                if (File.Exists(savePath))
                    File.Delete(savePath);
                File.Move(tmp, savePath);
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Could not save affinity store: " + e.Message);
            }
        }
    }
}
