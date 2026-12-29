using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

#pragma warning disable 0649
namespace Gfl2.Destroyer
{
    [Serializable]
    public sealed class EchelonBanterLine
    {
        public string speakerSlug = "";
        public string trigger = "OnMutter";
        public string customTriggerKey = "";
        public string exactClip = "";
        public float delayAfterPrev = 1.85f;
    }

    [Serializable]
    public sealed class EchelonBanterScene
    {
        public string id = "";
        public string occasion = "peace"; // deploy | peace | kill | commander_hurt
        public string[] requiredDolls;
        public float weight = 1.0f;
        public EchelonBanterLine[] lines;
    }

    [Serializable]
    public sealed class EchelonBanterManifest
    {
        public int version = 1;
        public EchelonBanterScene[] scenes;
    }

    // Coordinates Echelon tactical acknowledgments, 8 canonical GFL2 squad formation synergy toasts,
    // and optional custom echelon-banter.json scenes while deferring multi-turn banter cleanly to Gfl2InteractionEngine!
    internal sealed class EchelonBanterEngine : IDisposable
    {
        private struct ScheduledSpeech
        {
            public float FireTime;
            public EchelonMemberState Member;
            public Player DirectPlayer;
            public EPhraseTrigger Trigger;
            public string CustomTriggerKey;
            public string ExactClip;
            public bool CancelIfCombat;
        }

        private static EchelonBanterEngine active;

        private readonly DestroyerAppearance plugin;
        private readonly List<EchelonBanterScene> customScenes = new List<EchelonBanterScene>();
        private readonly List<ScheduledSpeech> queue = new List<ScheduledSpeech>(8);
        private readonly HashSet<string> playedDeployScenesThisRaid = new HashSet<string>(StringComparer.Ordinal);

        private float nextPeaceBanterTime;
        private float lastKillPraiseTime = -99f;
        private bool deployBanterTriggered;
        private bool raidStartedClockSynced;
        private float raidStartTime;

        // Canonical 8 GFL2 Squads using exact wardrobe.json character slugs!
        private static readonly (string TeamName, string[] Slugs)[] IconicTeams =
        {
            ("【战术编队·404小队】可露凯、米什缇、维克托、安朵丝、比悠卡同场集结，隐秘机动协同已激活！",
                new[] { "clukay", "mishty", "vector", "andoris", "biyoca" }),
            ("【战术编队·艾莫号核心组】闪电、纳美西丝、克罗丽科、寇尔芙同场出击！",
                new[] { "groza", "ots14", "nemesis", "nemesisgnosis", "charolic", "colphne", "colphnedoppelgaenger" }),
            ("【战术编队·前格里芬AR】莱娅、莱娜、利瓦、罗贝拉同场重聚，心智协同率突破上限！",
                new[] { "leva", "lenna", "lene", "robella", "soppo" }),
            ("【战术编队·忤逆小队】威玛西娜、阿尔芭、妮基塔同场出击，重装火力压制全开！",
                new[] { "voymastina", "alva", "nikketa" }),
            ("【战术编队·霜降小队】琼玖、托洛洛、塞布丽娜、夏克里同场集结！",
                new[] { "qiongjiu", "tololo", "sabrina", "sharkry" }),
            ("【战术编队·糖猫咖啡馆】春田、玛绮朵、桑朵莱希、夏克里同场集结，优雅清场开始！",
                new[] { "springfield", "macqiato", "centaureissi", "sharkry" }),
            ("【战术编队·季风乐队】绛雨、黛烟、朝晖、秋桦同场协奏，战术机动拉满！",
                new[] { "jiangyu", "daiyan", "zhaohui", "qiuhua" }),
            ("【战术编队·北极狐治安组】索米、乌尔丽德、杜莎妮、波波沙、莫辛纳甘、纳甘同场出勤！",
                new[] { "suomi", "ullrid", "dusevnyj", "papasha", "mosinnagant", "nagant" })
        };

        internal EchelonBanterEngine(DestroyerAppearance owner)
        {
            plugin = owner;
            active = this;
            LoadOptionalManifest();
        }

        private static bool HasInteractionV2Active()
        {
            var eng = Gfl2InteractionEngine.Instance;
            return eng != null && eng.IsReady;
        }

        private void LoadOptionalManifest()
        {
            try
            {
                string dir = Path.GetDirectoryName(plugin.Info.Location) ?? "";
                string path = Path.Combine(dir, "Audio", "echelon-banter.json");
                if (!File.Exists(path)) return;
                var loaded = JsonConvert.DeserializeObject<EchelonBanterManifest>(File.ReadAllText(path));
                if (loaded?.scenes != null)
                {
                    customScenes.AddRange(loaded.scenes.Where(s => s != null && s.lines != null && s.lines.Length > 0));
                    Rendering.Plugin.Log?.LogInfo("[GFL2-Echelon] Loaded " + customScenes.Count + " custom multi-character banter scenes.");
                }
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-Echelon] Optional echelon-banter.json parse warning: " + e.Message);
            }
        }

        internal void ResetRaid()
        {
            queue.Clear();
            playedDeployScenesThisRaid.Clear();
            deployBanterTriggered = false;
            raidStartedClockSynced = false;
            raidStartTime = Time.time;
            nextPeaceBanterTime = Time.time + UnityEngine.Random.Range(42f, 70f);
        }

        internal void NotifyDollDeployed(EchelonMemberState member)
        {
            if (member == null) return;
            if (!deployBanterTriggered)
            {
                deployBanterTriggered = true;
                raidStartTime = Time.time;
                nextPeaceBanterTime = Time.time + UnityEngine.Random.Range(48f, 78f);
            }
        }

        internal void Tick(Player mainPlayer)
        {
            var members = EchelonRuntime.ActiveMembers;
            if (members.Count == 0 || mainPlayer == null)
            {
                queue.Clear();
                return;
            }

            float now = Time.time;
            bool gameStarted = !Singleton<AbstractGame>.Instantiated || Singleton<AbstractGame>.Instance == null ||
                               Singleton<AbstractGame>.Instance.Status == GameStatus.Started;
            if (!gameStarted)
                return;

            if (deployBanterTriggered && !raidStartedClockSynced)
            {
                raidStartedClockSynced = true;
                raidStartTime = now;
                nextPeaceBanterTime = Mathf.Max(nextPeaceBanterTime, now + UnityEngine.Random.Range(42f, 68f));
            }

            bool v2Active = HasInteractionV2Active();
            bool v2Busy = v2Active && Gfl2InteractionEngine.Instance.IsSequencePlaying;

            // 1. Trigger deploy squad synergy toast once raid is live & audio settled (~3.8s after GameStatus.Started)
            if (deployBanterTriggered && raidStartedClockSynced && playedDeployScenesThisRaid.Count == 0 &&
                now - raidStartTime >= 3.8f && WardrobeVoiceEvents.HasDeploymentGreetingCompleted)
            {
                playedDeployScenesThisRaid.Add("__deploy_done__");
                CheckIconicTeamSynergy();
                bool v2HandledDeploy = v2Active && (Gfl2InteractionEngine.Instance?.HandledDeploymentThisRaid ?? false);
                if (!v2Busy && !v2HandledDeploy && !IsAnySquadMemberInCloseCombat() &&
                    (plugin?.Audio == null || !plugin.Audio.IsAnyFriendlySpeakingRightNow))
                {
                    if (!TryScheduleCustomScene("deploy"))
                        ScheduleDefaultDeployRollCall();
                }
            }

            // 2. Process scheduled multi-turn speech queue
            bool squadInCombat = IsAnySquadMemberInCombat();
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                var item = queue[i];
                if (item.CancelIfCombat && (squadInCombat || v2Busy))
                {
                    queue.RemoveAt(i);
                    continue;
                }
                if (now >= item.FireTime)
                {
                    queue.RemoveAt(i);
                    if (item.DirectPlayer != null)
                        SpeakDirectPlayer(item.DirectPlayer, item.Trigger);
                    else
                        SpeakImmediate(item.Member, item.Trigger, item.CustomTriggerKey, item.ExactClip);
                }
            }

            // 3. Periodic out-of-combat check-in banter (fills calm patrol gaps whenever InteractionV2 had no matching pair/combo recently!)
            if (now >= nextPeaceBanterTime)
            {
                nextPeaceBanterTime = now + UnityEngine.Random.Range(85f, 125f);
                float sinceV2Scene = Time.unscaledTime - (Gfl2InteractionEngine.Instance?.LastScenePlayedAt ?? -999f);
                if (!squadInCombat && queue.Count == 0 && !v2Busy && sinceV2Scene >= 75f)
                {
                    if (!TryScheduleCustomScene("peace"))
                        ScheduleDefaultPeaceCheckIn(mainPlayer);
                }
            }
        }

        internal void PlayDollAcknowledge(EchelonMemberState member, EPhraseTrigger trigger)
        {
            if (member == null || !member.IsAlive) return;
            queue.RemoveAll(q => q.CancelIfCombat);
            SpeakImmediate(member, trigger, null, null);
        }

        private void CheckIconicTeamSynergy()
        {
            var presentSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                if (m != null && !string.IsNullOrEmpty(m.CharacterSlug))
                    presentSlugs.Add(m.CharacterSlug);
            }
            var selfChoice = plugin.AppearanceEnabled ? plugin.Catalog?.FindPlayable(plugin.ChoiceId) : null;
            if (selfChoice?.Character?.id != null)
            {
                string[] sp = selfChoice.Character.id.Split('.');
                if (sp.Length >= 2) presentSlugs.Add(sp[1]);
            }

            foreach (var team in IconicTeams)
            {
                int hits = 0;
                for (int i = 0; i < team.Slugs.Length; i++)
                {
                    if (presentSlugs.Contains(team.Slugs[i])) hits++;
                }
                if (hits >= 2)
                {
                    EchelonRaidManager.NotificationManagerClass_Notify(team.TeamName);
                    break;
                }
            }
        }

        private void ScheduleDefaultDeployRollCall()
        {
            var alive = EchelonRuntime.ActiveMembers.Where(m => m != null && m.IsAlive).ToList();
            if (alive.Count == 0) return;

            float delay = 0.6f;
            queue.Add(new ScheduledSpeech
            {
                FireTime = Time.time + delay,
                Member = alive[0],
                Trigger = EPhraseTrigger.Ready,
                CancelIfCombat = false
            });

            if (alive.Count >= 2)
            {
                queue.Add(new ScheduledSpeech
                {
                    FireTime = Time.time + delay + 2.4f,
                    Member = alive[1],
                    Trigger = EPhraseTrigger.Roger,
                    CancelIfCombat = false
                });
            }
        }

        private void ScheduleDefaultPeaceCheckIn(Player mainPlayer)
        {
            var alive = EchelonRuntime.ActiveMembers
                .Where(m => m != null && m.IsAlive && !m.IsDowned && m.Player != null &&
                            (mainPlayer == null || (m.Player.Position - mainPlayer.Position).sqrMagnitude <= 32f * 32f))
                .ToList();
            if (alive.Count == 0) return;

            // Never emit a lonely solo OnMutter — always schedule a 2-person interactive tactical check-in!
            if (alive.Count == 1)
            {
                if (mainPlayer == null || mainPlayer.HealthController == null || !mainPlayer.HealthController.IsAlive)
                    return;
                bool cmdFirst = UnityEngine.Random.value < 0.55f;
                if (cmdFirst)
                {
                    queue.Add(new ScheduledSpeech
                    {
                        FireTime = Time.time + 0.15f,
                        DirectPlayer = mainPlayer,
                        Trigger = UnityEngine.Random.value < 0.5f ? EPhraseTrigger.Clear : EPhraseTrigger.Ready,
                        CancelIfCombat = true
                    });
                    queue.Add(new ScheduledSpeech
                    {
                        FireTime = Time.time + 2.25f,
                        Member = alive[0],
                        Trigger = UnityEngine.Random.value < 0.5f ? EPhraseTrigger.Roger : EPhraseTrigger.Covering,
                        CancelIfCombat = true
                    });
                }
                else
                {
                    queue.Add(new ScheduledSpeech
                    {
                        FireTime = Time.time + 0.15f,
                        Member = alive[0],
                        Trigger = EPhraseTrigger.Clear,
                        CancelIfCombat = true
                    });
                    queue.Add(new ScheduledSpeech
                    {
                        FireTime = Time.time + 2.25f,
                        DirectPlayer = mainPlayer,
                        Trigger = UnityEngine.Random.value < 0.5f ? EPhraseTrigger.Roger : EPhraseTrigger.GoodWork,
                        CancelIfCombat = true
                    });
                }
                return;
            }

            int a = UnityEngine.Random.Range(0, alive.Count);
            int b = (a + 1 + UnityEngine.Random.Range(0, alive.Count - 1)) % alive.Count;

            queue.Add(new ScheduledSpeech
            {
                FireTime = Time.time + 0.15f,
                Member = alive[a],
                Trigger = UnityEngine.Random.value < 0.6f ? EPhraseTrigger.Clear : EPhraseTrigger.Ready,
                CancelIfCombat = true
            });
            queue.Add(new ScheduledSpeech
            {
                FireTime = Time.time + 2.35f,
                Member = alive[b],
                Trigger = UnityEngine.Random.value < 0.5f ? EPhraseTrigger.Roger : EPhraseTrigger.Covering,
                CancelIfCombat = true
            });
        }

        internal static bool TryTriggerInteractivePairCheckIn(Player mainPlayer, Player initiator)
        {
            var eng = active;
            if (eng == null || mainPlayer == null || eng.queue.Count > 0 || IsAnySquadMemberInCombat())
                return false;
            if (eng.plugin?.Audio != null && eng.plugin.Audio.IsAnyFriendlySpeakingRightNow)
                return false;

            eng.ScheduleDefaultPeaceCheckIn(mainPlayer);
            if (eng.queue.Count > 0)
            {
                eng.nextPeaceBanterTime = Time.time + UnityEngine.Random.Range(42f, 65f);
                return true;
            }
            return false;
        }

        private void SpeakDirectPlayer(Player player, EPhraseTrigger trigger)
        {
            try
            {
                if (player == null || player.HealthController == null || !player.HealthController.IsAlive)
                    return;
                plugin?.Audio?.PlayStandardTrigger(player, trigger, false);
            }
            catch { }
        }

        private bool TryScheduleCustomScene(string occasion)
        {
            if (customScenes.Count == 0) return false;
            var bySlug = new Dictionary<string, EchelonMemberState>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in EchelonRuntime.ActiveMembers)
            {
                if (m != null && m.IsAlive && !string.IsNullOrEmpty(m.CharacterSlug) && !bySlug.ContainsKey(m.CharacterSlug))
                    bySlug[m.CharacterSlug] = m;
            }

            var eligible = new List<EchelonBanterScene>();
            for (int i = 0; i < customScenes.Count; i++)
            {
                var sc = customScenes[i];
                if (!string.Equals(sc.occasion, occasion, StringComparison.OrdinalIgnoreCase)) continue;
                bool allPresent = true;
                if (sc.requiredDolls != null)
                {
                    for (int r = 0; r < sc.requiredDolls.Length; r++)
                    {
                        if (!bySlug.ContainsKey(sc.requiredDolls[r])) { allPresent = false; break; }
                    }
                }
                if (allPresent) eligible.Add(sc);
            }

            if (eligible.Count == 0) return false;
            var chosen = eligible[UnityEngine.Random.Range(0, eligible.Count)];
            float cursor = Time.time + 0.35f;
            for (int i = 0; i < chosen.lines.Length; i++)
            {
                var ln = chosen.lines[i];
                if (!bySlug.TryGetValue(ln.speakerSlug ?? "", out var speaker)) continue;
                if (!Enum.TryParse(ln.trigger ?? "OnMutter", true, out EPhraseTrigger parsedTrig))
                    parsedTrig = EPhraseTrigger.OnMutter;
                if (i > 0) cursor += Mathf.Clamp(ln.delayAfterPrev, 0.8f, 6.0f);
                queue.Add(new ScheduledSpeech
                {
                    FireTime = cursor,
                    Member = speaker,
                    Trigger = parsedTrig,
                    CustomTriggerKey = ln.customTriggerKey,
                    ExactClip = ln.exactClip,
                    CancelIfCombat = occasion != "kill"
                });
            }
            return queue.Count > 0;
        }

        private static bool IsAnySquadMemberInCloseCombat(float maxDist = 22f)
        {
            var list = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i]?.BotOwner;
                if (b?.Memory == null) continue;
                if (b.Memory.IsUnderFire) return true;
                if (b.Memory.HaveEnemy && b.Memory.GoalEnemy != null && b.Memory.GoalEnemy.Distance <= maxDist)
                    return true;
            }
            return false;
        }

        private static bool IsAnySquadMemberInCombat()
        {
            var list = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i]?.BotOwner;
                if (b?.Memory != null && (b.Memory.HaveEnemy || b.Memory.IsUnderFire))
                    return true;
            }
            return false;
        }

        private void SpeakImmediate(EchelonMemberState member, EPhraseTrigger trigger, string customKey, string exactClip)
        {
            try
            {
                if (member == null || !member.IsAlive || member.Player?.Speaker == null)
                    return;

                if (!string.IsNullOrEmpty(exactClip) && plugin?.Audio != null)
                {
                    plugin.Audio.PlayExactRelativeClip(member.Player, exactClip, false, out _);
                    return;
                }

                if (!string.IsNullOrEmpty(customKey) && plugin?.Audio != null)
                {
                    plugin.Audio.PlayCustomTrigger(member.Player, customKey, false);
                    return;
                }

                bool prevExplicit = CharacterAudio.ExplicitEscortScriptedSay;
                try
                {
                    CharacterAudio.ExplicitEscortScriptedSay = true;
                    member.Player.Say(trigger, true, 0f, (ETagStatus)0, 100, true);
                }
                finally
                {
                    CharacterAudio.ExplicitEscortScriptedSay = prevExplicit;
                }
            }
            catch
            {
            }
        }

        internal static void NotifyCommanderKilledEnemyFallback(Player main, Player victim)
        {
            try
            {
                var eng = active;
                if (eng == null || victim == null || main == null) return;
                if (EchelonRuntime.ActiveMembers.Count == 0) return;
                if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) return;
                if (SquadInteractiveDirector.Instance != null && SquadInteractiveDirector.Instance.HasPendingRelays) return;
                if (eng.plugin?.Audio != null && eng.plugin.Audio.IsAnyFriendlySpeakingRightNow) return;
                if (EchelonRuntime.IsProtectedFriendly(victim)) return;

                float now = Time.time;
                if (now - eng.lastKillPraiseTime < 34f) return;

                EchelonMemberState closest = null;
                float bestDist = 36f;
                foreach (var m in EchelonRuntime.ActiveMembers)
                {
                    if (m == null || !m.IsAlive || m.Player == null) continue;
                    float d = Vector3.Distance(m.Player.Position, main.Position);
                    if (d < bestDist) { bestDist = d; closest = m; }
                }
                if (closest != null && UnityEngine.Random.value < 0.38f)
                {
                    eng.lastKillPraiseTime = now;
                    eng.queue.Add(new ScheduledSpeech
                    {
                        FireTime = now + UnityEngine.Random.Range(0.45f, 0.95f),
                        Member = closest,
                        Trigger = UnityEngine.Random.value < 0.55f ? EPhraseTrigger.GoodWork : EPhraseTrigger.EnemyDown,
                        CancelIfCombat = false
                    });
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            queue.Clear();
            if (active == this) active = null;
        }
    }
}
