using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.Weather;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Full V2 Modular Multi-Turn Interaction, Affinity Branching & Situational Easter-Egg Engine:
    //   1. Strict Male Commander Skin Lock (`gfl2.commandermale.cn29186`): never treats doll skins as Commander!
    //   2. Solo-Duo (`双人独处`, 1 alive companion & 1 alive GFL2 doll) vs Multi-Doll Squad (`>= 2` dolls) separation.
    //   3. Strict Squad Affinity Consistency Gate (`AllLow` vs `AllHigh`; `MixedMismatch` skips affinity-gated group scenes!).
    //   4. Shuffled non-repeating branch decks across all Solo-Duo whispers, 24 Golden Combos, 50 Multi-Branch Doll Banter pairs,
    //      12 Pure-Doll Faction Squads, Raid Situational/Loot Easter Eggs, and 16+28 Boss Encounters.
    //   5. 100% Modular Skin-to-Skin Closure: any actor switched to Vanilla Tarkov (`choice == null`) stays 100% silent.
    internal sealed class Gfl2InteractionEngine : IDisposable
    {
        #region JSON Schema Models
        #pragma warning disable 0649
        [Serializable]
        private sealed class TurnSpec
        {
            public string speaker;
            public string role;
            public string char_id;
            public string wav;

            // V2 uses speaker, later additions can also carry char_id.
            [JsonIgnore] public string SpeakerId => string.IsNullOrEmpty(char_id) ? speaker : char_id;
        }

        [Serializable]
        private sealed class BranchSpec
        {
            public string[] required_dolls;
            public TurnSpec[] turns;
        }

        [Serializable]
        private sealed class SoloDuoBuckets
        {
            public BranchSpec[] deploy_low;
            public BranchSpec[] patrol_low;
            public BranchSpec[] deploy_high;
            public BranchSpec[] coop_kill_high;
            public BranchSpec[] protect_cmdr_high;
            public BranchSpec[] patrol_high;
            public BranchSpec[] exfil_high;
        }

        [Serializable]
        private sealed class SquadGenericSpec
        {
            public Dictionary<string, string[]> cmdr_calls;
            public Dictionary<string, string[]> doll_replies_low;
            public Dictionary<string, string[]> doll_replies_high;
        }

        [Serializable]
        private sealed class ComboGroupSpec
        {
            public string id;
            public BranchSpec[] low_branches;
            public BranchSpec[] high_branches;
        }

        [Serializable]
        private sealed class CanonicalSquadSpec
        {
            public string id;
            public string[] required_dolls;
            public TurnSpec[] turns;
        }

        [Serializable]
        private sealed class BanterPairSpec
        {
            public string id;
            public string[] dolls;
            public BranchSpec[] branches;
        }

        [Serializable]
        private sealed class DuoLootGoldSpec
        {
            public string finder;
            public string partner;
            public TurnSpec[] turns;
        }

        [Serializable]
        private sealed class DollEasterSpec
        {
            public DuoLootGoldSpec[] duo_loot_gold;
            public Dictionary<string, Dictionary<string, string[]>> solo_by_category;
            public Dictionary<string, string> mutual_heal_healers;
            public Dictionary<string, string> mutual_heal_thanks;
        }

        [Serializable]
        private sealed class CmdrBossSpec
        {
            public string id;
            public string[] enemy_char_ids;
            public string enemy_skin_id;
            public string spot_wav;
            public TurnSpec[] clash_turns;
            public string kill_wav;
        }

        [Serializable]
        private sealed class DollNemesisSpec
        {
            public string id;
            public string doll_char_id;
            public string[] enemy_char_ids;
            public string enemy_skin_id;
            public TurnSpec[] engage_turns;
            public string kill_wav;
        }

        [Serializable]
        private sealed class InteractionManifest
        {
            public int version;
            public string commander_id;
            public Dictionary<string, string[]> cmdr_easter_eggs;
            public Dictionary<string, SoloDuoBuckets> solo_duo;
            public SquadGenericSpec squad_generic;
            public ComboGroupSpec[] golden_combos;
            public CanonicalSquadSpec[] canonical_cmdr_squads;
            public ComboGroupSpec[] pure_doll_squads;
            public BanterPairSpec[] doll_banter_pairs;
            public DollEasterSpec doll_easter_eggs;
            public CmdrBossSpec[] cmdr_boss_encounters;
            public DollNemesisSpec[] doll_boss_nemesis;
        }

        [Serializable]
        private sealed class RescueTierSpec
        {
            public TurnSpec[] turns;
        }

        [Serializable]
        private sealed class RescueDualTierSpec
        {
            public RescueTierSpec low;
            public RescueTierSpec high;
        }

        [Serializable]
        private sealed class RescueEasterPairSpec
        {
            public string id;
            public string rescuer;
            public string rescued;
            public TurnSpec[] turns;
        }

        [Serializable]
        private sealed class GenericAllyRescueSpec
        {
            public string rescue_ally_wav;
            public string rescued_by_ally_wav;
        }

        [Serializable]
        private sealed class RescueInteractionManifest
        {
            public int version;
            public string commander_id;
            public Dictionary<string, RescueDualTierSpec> cmdr_rescues_doll;
            public Dictionary<string, RescueDualTierSpec> doll_rescues_cmdr;
            public RescueEasterPairSpec[] doll_easter_rescues;
            public Dictionary<string, GenericAllyRescueSpec> generic_ally_rescue;
        }
        #pragma warning restore 0649
        #endregion

        private sealed class ScheduledTurn
        {
            public Player Actor;
            public string ExpectedCharId; // null if enemy boss already verified
            public string Wav;
            public bool Urgent;
        }

        private sealed class ShuffledDeck
        {
            public int[] Order;
            public int Cursor;
        }

        internal static Gfl2InteractionEngine Instance { get; private set; }

        private readonly DestroyerAppearance owner;
        private readonly Harmony hooks = new Harmony("local.gfl2.wardrobe.interactionsv2");
        private InteractionManifest manifest;
        private RescueInteractionManifest rescueManifest;
        private readonly Dictionary<string, List<RescueEasterPairSpec>> easterRescueByPair =
            new Dictionary<string, List<RescueEasterPairSpec>>(StringComparer.Ordinal);

        // Live Turn Sequencer state
        private readonly Queue<ScheduledTurn> activeQueue = new Queue<ScheduledTurn>(6);
        private float nextTurnAt;
        private int activeTurnIndex;
        private bool activeAbortOnCombat;
        private bool activeIsRescuePriority;
        private string activeSceneLabel = "InteractionLine";
        private float lastRedirectedInteractionAt = -999f;
        private string lastGenericSquadResponderCid = "";

        // Per-session shuffled non-repeating branch decks
        private readonly Dictionary<string, ShuffledDeck> decks = new Dictionary<string, ShuffledDeck>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>(StringComparer.Ordinal);

        // Per-raid state
        private GameWorld trackedWorld;
        private float raidStableAt = -1f;
        private float lastCombatAt = -999f;
        private float nextPatrolSceneAt;
        private float nextEnvPollAt;
        private bool mapBriefingPlayed;
        private bool weatherEasterPlayed;
        private bool nvgEasterPlayed;
        private bool overweightEasterPlayed;
        private bool lastNvgState;
        private bool clutchEligibleUntilHealed;
        private float clutchEligibleUntilTime;
        private int consecutiveEmptyContainers;
        private ExfiltrationPoint trackedExfilPoint;
        private float exfilFinishAt = -1f;
        private bool exfilFinal5sPlayed;
        private bool exfilXpAwarded;

        private readonly HashSet<string> bossSpottedIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> bossClashedIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> bossKilledIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<int> inspectedContainerIds = new HashSet<int>();
        private readonly Queue<float> cmdrKillWindow = new Queue<float>(8);

        internal bool IsReady => manifest != null || rescueManifest != null;
        internal bool IsSequencePlaying => activeQueue.Count > 0 || Time.unscaledTime < nextTurnAt;
        internal bool HandledDeploymentThisRaid { get; private set; }
        internal float LastScenePlayedAt { get; private set; } = -999f;
        internal SquadInteractiveDirector TacticalDirector { get; private set; }

        internal Gfl2InteractionEngine(DestroyerAppearance plugin, string pluginDirectory)
        {
            owner = plugin;
            Instance = this;
            LoadManifest(Path.Combine(pluginDirectory, "Audio", "interactions-v2.json"));
            LoadRescueManifest(Path.Combine(pluginDirectory, "Audio", "interactions-rescue.json"));
            LoadRefitManifest(Path.Combine(pluginDirectory, "Audio", "interactions-refit.json"));
            TacticalDirector = new SquadInteractiveDirector(plugin, pluginDirectory);
            InstallExtraHooks();
        }

        private void LoadManifest(string path)
        {
            if (!File.Exists(path))
            {
                Rendering.Plugin.Log?.LogWarning("interactions-v2.json not found at " + path);
                return;
            }
            try
            {
                manifest = JsonConvert.DeserializeObject<InteractionManifest>(File.ReadAllText(path));
                Rendering.Plugin.Log?.LogInfo("Loaded GFL2 V2 Interaction Manifest (solo_duo=" +
                    (manifest?.solo_duo?.Count ?? 0) + ", golden_combos=" + (manifest?.golden_combos?.Length ?? 0) +
                    ", banter_pairs=" + (manifest?.doll_banter_pairs?.Length ?? 0) + ").");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Failed to parse interactions-v2.json: " + e.Message);
            }
        }

        private void LoadRescueManifest(string path)
        {
            easterRescueByPair.Clear();
            if (!File.Exists(path))
                return;
            try
            {
                rescueManifest = JsonConvert.DeserializeObject<RescueInteractionManifest>(File.ReadAllText(path));
                if (rescueManifest?.doll_easter_rescues != null)
                {
                    for (int i = 0; i < rescueManifest.doll_easter_rescues.Length; i++)
                    {
                        var er = rescueManifest.doll_easter_rescues[i];
                        if (er == null || string.IsNullOrEmpty(er.rescuer) || string.IsNullOrEmpty(er.rescued) ||
                            er.turns == null || er.turns.Length == 0)
                            continue;
                        string key = er.rescuer + "|" + er.rescued;
                        if (!easterRescueByPair.TryGetValue(key, out var list))
                        {
                            list = new List<RescueEasterPairSpec>(2);
                            easterRescueByPair[key] = list;
                        }
                        list.Add(er);
                    }
                }
                Rendering.Plugin.Log?.LogInfo("Loaded GFL2 Mutual Rescue Voice Manifest (cmdr_to_doll=" +
                    (rescueManifest?.cmdr_rescues_doll?.Count ?? 0) + ", doll_to_cmdr=" +
                    (rescueManifest?.doll_rescues_cmdr?.Count ?? 0) + ", easter_pairs=" +
                    (rescueManifest?.doll_easter_rescues?.Length ?? 0) + ", generic_ally=" +
                    (rescueManifest?.generic_ally_rescue?.Count ?? 0) + ").");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Failed to parse interactions-rescue.json: " + e.Message);
            }
        }

        private void InstallExtraHooks()
        {
            try
            {
                var checkAmmo = AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.CheckAmmo));
                if (checkAmmo != null)
                    hooks.Patch(checkAmmo, postfix: new HarmonyMethod(typeof(Gfl2InteractionEngine), nameof(AfterCheckAmmo)));

                var contInteract = AccessTools.Method(typeof(LootableContainer), "Interact", new[] { typeof(InteractionResult) });
                if (contInteract != null)
                    hooks.Patch(contInteract, postfix: new HarmonyMethod(typeof(Gfl2InteractionEngine), nameof(AfterContainerInteract)));
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("Optional interaction hook skipped: " + e.GetBaseException().Message);
            }
        }

        #region Squad & Skin Discovery Helpers
        private int maxFriendlyCompanionsThisRaid;

        private struct SquadSnapshot
        {
            public Player Main;
            public WardrobeChoice MainChoice;
            public string MainCharId;
            public bool LocalIsCommander;
            public bool LocalIsDoll;
            public int AliveFriendlyCompanions; // Nearby alive human/AI friendly companions (including Vanilla!) within 48m
            public int TotalAliveFriendlyCompanionsMapWide; // ALL alive friendly companions across the entire map (no distance cutoff!)
            public int MaxFriendlyCompanionsSeenThisRaid; // High-water mark of configured/alive squad companions in this raid
            public List<Player> AliveDollPlayers; // Nearby alive friendly GFL2 playable dolls (within 48m; includes Main if Main is Doll)
            public List<string> AliveDollIds;
            public Dictionary<string, Player> DollMap; // charId -> closest nearby alive friendly Player wearing it
        }

        private int CountConfiguredSortieEscorts(Player main)
        {
            try
            {
                if (main == null || main.Side == EPlayerSide.Savage)
                    return 0;
                if (!EchelonSettings.Current.MasterEnabled || owner?.Assignments == null)
                    return 0;
                // Only count local Echelon sortie slots when this instance actually owns BotSpawner (SP or Fika Host)
                if (!Singleton<IBotGame>.Instantiated || Singleton<IBotGame>.Instance?.BotsController?.BotSpawner == null)
                    return 0;

                int count = 0;
                for (int s = 1; s <= WardrobeAssignments.EscortSeats; s++)
                {
                    var sc = EchelonSettings.GetSlot(s);
                    if (sc == null || !sc.DeployEnabled) continue;
                    var pool = owner.Assignments.GetCustomPool("escort." + s);
                    if (pool != null && pool.Length > 0 && owner.Catalog?.FindNonSelfPlayable(pool[0]) != null)
                        count++;
                }
                return count;
            }
            catch
            {
                return 0;
            }
        }

        private SquadSnapshot CaptureSquad(GameWorld world, Player main, bool includeDowned = false)
        {
            var snap = new SquadSnapshot
            {
                Main = main,
                MainChoice = owner?.AudioChoice(main),
                AliveDollPlayers = new List<Player>(6),
                AliveDollIds = new List<string>(6),
                DollMap = new Dictionary<string, Player>(StringComparer.Ordinal)
            };
            snap.MainCharId = snap.MainChoice?.Character?.id ?? "";
            snap.LocalIsCommander = string.Equals(snap.MainCharId, DollAffinityStore.CommanderCharId, StringComparison.Ordinal);
            snap.LocalIsDoll = DollAffinityStore.IsPlayableDollId(snap.MainCharId);

            if (snap.LocalIsDoll && (includeDowned || !CharacterAudio.IsPlayerDowned(main)))
            {
                snap.AliveDollPlayers.Add(main);
                snap.AliveDollIds.Add(snap.MainCharId);
                snap.DollMap[snap.MainCharId] = main;
            }

            var players = world?.RegisteredPlayers;
            if (players == null || main == null) return snap;

            float maxDistSqr = 48f * 48f;
            for (int i = 0; i < players.Count; i++)
            {
                var member = players[i];
                if (!SquadVoiceFilter50.IsCompanion(owner, main, member) || member.HealthController?.IsAlive != true) continue;
                snap.TotalAliveFriendlyCompanionsMapWide++;
                if ((member.Position - main.Position).sqrMagnitude > maxDistSqr) continue;
                snap.AliveFriendlyCompanions++;
                // Keep remote views in audience counts without scripting their audio.
                var p = Gfl2Cast.As<Player>(member);
                if (p == null) continue;
                if (!includeDowned && CharacterAudio.IsPlayerDowned(p)) continue;
                var ch = owner.AudioChoice(p);
                string cid = ch?.Character?.id;
                if (DollAffinityStore.IsPlayableDollId(cid))
                {
                    snap.AliveDollPlayers.Add(p);
                    if (!snap.DollMap.TryGetValue(cid, out var prev) ||
                        (p.Position - main.Position).sqrMagnitude < (prev.Position - main.Position).sqrMagnitude)
                    {
                        if (!snap.DollMap.ContainsKey(cid))
                            snap.AliveDollIds.Add(cid);
                        snap.DollMap[cid] = p;
                    }
                }
            }

            int activeEchelonAlive = 0;
            var activeMembers = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < activeMembers.Count; i++)
            {
                if (activeMembers[i] != null && activeMembers[i].IsAlive
                    && main.Side != EPlayerSide.Savage
                    )
                    activeEchelonAlive++;
            }
            if (activeEchelonAlive > snap.TotalAliveFriendlyCompanionsMapWide)
                snap.TotalAliveFriendlyCompanionsMapWide = activeEchelonAlive;

            int configuredEscorts = CountConfiguredSortieEscorts(main);
            int currentFloor = Math.Max(configuredEscorts, snap.TotalAliveFriendlyCompanionsMapWide);
            if (currentFloor > maxFriendlyCompanionsThisRaid)
                maxFriendlyCompanionsThisRaid = currentFloor;
            snap.MaxFriendlyCompanionsSeenThisRaid = maxFriendlyCompanionsThisRaid;

            return snap;
        }

        private bool IsSoloDuoActive(in SquadSnapshot snap, out Player partnerPlayer, out string partnerCid, out SoloDuoBuckets buckets)
        {
            partnerPlayer = null;
            partnerCid = null;
            buckets = null;
            if (!snap.LocalIsCommander) return false;
            // Strict True Solo-Duo gate:
            //   1) Entire map has ONLY 1 friendly companion (never fires when 2nd/3rd squadmates are >48m away or in FreeHunt!)
            //   2) Raid genuinely launched with 1 companion (`MaxFriendlyCompanionsSeenThisRaid == 1` — never fires while 2nd escort is still spawning, nor after teammates died!)
            //   3) That single companion is within 48m and wears a GFL2 playable doll skin.
            if (snap.TotalAliveFriendlyCompanionsMapWide != 1 ||
                snap.MaxFriendlyCompanionsSeenThisRaid != 1 ||
                snap.AliveFriendlyCompanions != 1 ||
                snap.AliveDollPlayers.Count != 1)
            {
                return false;
            }

            partnerPlayer = snap.AliveDollPlayers[0];
            partnerCid = snap.AliveDollIds[0];
            return manifest?.solo_duo != null && manifest.solo_duo.TryGetValue(partnerCid, out buckets) && buckets != null;
        }

        private static bool EnemyMatchesSpec(WardrobeChoice enemyChoice, string[] allowedCharIds, string requiredSkinId)
        {
            // Strict self-contained boundary: Vanilla enemies (`enemyChoice == null`) NEVER match GFL2 boss specs!
            if (enemyChoice?.Character == null || allowedCharIds == null || allowedCharIds.Length == 0)
                return false;
            string cid = enemyChoice.Character.id ?? "";
            string sid = enemyChoice.Skin?.id ?? "";
            bool idOk = false;
            for (int i = 0; i < allowedCharIds.Length; i++)
            {
                if (string.Equals(cid, allowedCharIds[i], StringComparison.Ordinal))
                {
                    idOk = true;
                    break;
                }
            }
            if (!idOk) return false;
            if (!string.IsNullOrEmpty(requiredSkinId) && !string.Equals(sid, requiredSkinId, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }
        #endregion

        #region Non-Repeating Shuffled Deck & Turn Scheduler
        private int NextShuffledIndex(string deckKey, int count)
        {
            if (count <= 1) return 0;
            if (!decks.TryGetValue(deckKey, out var deck) || deck.Order == null || deck.Order.Length != count || deck.Cursor >= count)
            {
                int prevLast = (deck?.Order != null && deck.Order.Length == count) ? deck.Order[count - 1] : -1;
                var order = new int[count];
                for (int i = 0; i < count; i++) order[i] = i;
                for (int i = count - 1; i > 0; i--)
                {
                    int j = UnityEngine.Random.Range(0, i + 1);
                    int tmp = order[i];
                    order[i] = order[j];
                    order[j] = tmp;
                }
                if (count > 1 && order[0] == prevLast)
                {
                    int tmp = order[0];
                    order[0] = order[count - 1];
                    order[count - 1] = tmp;
                }
                deck = new ShuffledDeck { Order = order, Cursor = 0 };
                decks[deckKey] = deck;
            }
            return deck.Order[deck.Cursor++];
        }

        private bool CheckAndSetCooldown(string key, float cooldownSec)
        {
            float now = Time.unscaledTime;
            if (cooldowns.TryGetValue(key, out float allowAt) && now < allowAt)
                return false;
            cooldowns[key] = now + cooldownSec;
            return true;
        }

        private bool HasWavAudio(string wav)
        {
            return !string.IsNullOrEmpty(wav) && owner?.Audio != null && owner.Audio.HasAudioFile(wav);
        }

        private bool HasAllTurnsAudio(TurnSpec[] specs)
        {
            if (specs == null || specs.Length == 0) return false;
            for (int i = 0; i < specs.Length; i++)
            {
                if (specs[i] == null || !HasWavAudio(specs[i].wav))
                    return false;
            }
            return true;
        }

        // Deployment and idle patrol previously shuffled the very same branch in two
        // independent decks. Remember successful scene openers across those decks.
        private readonly HashSet<string> ambientOpeners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool IsAmbientScene(string label) =>
            label == "Interaction:Deploy" || label == "Interaction:Patrol" || label == "Interaction:SquadCall" || label == "Interaction:DollBanter";

        private bool CanStartAmbient(string opener) =>
            VoiceSceneRules.CanOpenAmbientScene(opener) && !ambientOpeners.Contains(opener);

        private bool ReadyForAmbient(TurnSpec[] turns) =>
            HasAllTurnsAudio(turns) && CanStartAmbient(turns[0]?.wav);

        private bool StartTurnSequence(IList<ScheduledTurn> turns, bool abortOnCombat, bool isRescuePriority = false, string sceneLabel = "InteractionLine")
        {
            if (turns == null || turns.Count == 0 || owner?.Audio == null)
                return false;

            if (activeIsRescuePriority && IsSequencePlaying)
                return false;
            // Never let a non-rescue scene overwrite Turn 2 of an already-playing multi-turn exchange (e.g. Map_Factory briefing)!
            if (!isRescuePriority && IsSequencePlaying)
                return false;

            string opener = turns[0]?.Wav;
            bool ambient = IsAmbientScene(sceneLabel);
            if (ambient && !CanStartAmbient(opener)) return false;

            // Validate all actors exist, are alive, and have ready audio right now before starting!
            bool commanderPresent = owner.Audio.CommanderIsPresent();
            for (int i = 0; i < turns.Count; i++)
            {
                var t = turns[i];
                if (t?.Actor == null || string.IsNullOrEmpty(t.Wav)) return false;
                if (!owner.Audio.HasAudioFile(t.Wav)) return false;
                if (t.Actor.HealthController != null && !t.Actor.HealthController.IsAlive) return false;
                if (!isRescuePriority && CharacterAudio.IsPlayerDowned(t.Actor)) return false;
                if (!commanderPresent && DollAffinityStore.IsPlayableDollId(t.ExpectedCharId) &&
                    !CharacterAudio.AllowsExactAddress(t.Wav)) return false;
                if (!string.IsNullOrEmpty(t.ExpectedCharId) &&
                    owner.AudioChoice(t.Actor)?.Character?.id != t.ExpectedCharId) return false;
                owner.Audio.Track(t.Actor);
            }

            activeQueue.Clear();
            for (int i = 0; i < turns.Count; i++)
                activeQueue.Enqueue(turns[i]);

            activeTurnIndex = 0;
            activeAbortOnCombat = abortOnCombat;
            activeIsRescuePriority = isRescuePriority;
            activeSceneLabel = string.IsNullOrEmpty(sceneLabel) ? "InteractionLine" : sceneLabel;
            nextTurnAt = Time.unscaledTime;
            bool started = PumpTurnQueue();
            if (started)
            {
                if (ambient) ambientOpeners.Add(opener);
                LastScenePlayedAt = Time.unscaledTime;
            }
            return started;
        }

        private bool PumpTurnQueue()
        {
            float now = Time.unscaledTime;
            if (now < nextTurnAt) return true;
            if (activeQueue.Count == 0)
            {
                activeIsRescuePriority = false;
                return false;
            }

            if (activeAbortOnCombat && now - lastCombatAt < 3.2f)
            {
                activeQueue.Clear();
                activeIsRescuePriority = false;
                return false;
            }

            var turn = activeQueue.Dequeue();
            bool isFollowUpTurn = activeTurnIndex > 0;
            activeTurnIndex++;
            if (turn?.Actor == null || (!activeIsRescuePriority && CharacterAudio.IsPlayerDowned(turn.Actor)) ||
                 (turn.Actor.HealthController != null && !turn.Actor.HealthController.IsAlive))
            {
                activeQueue.Clear();
                activeIsRescuePriority = false;
                return false;
            }

            // Re-verify skin was not switched to Vanilla mid-raid
            var curChoice = owner?.AudioChoice(turn.Actor);
            if (curChoice?.Character == null)
            {
                activeQueue.Clear();
                activeIsRescuePriority = false;
                return false;
            }
            if (!string.IsNullOrEmpty(turn.ExpectedCharId) &&
                !string.Equals(curChoice.Character.id, turn.ExpectedCharId, StringComparison.Ordinal))
            {
                activeQueue.Clear();
                activeIsRescuePriority = false;
                return false;
            }

            // Turn 2+ of an already-started exchange uses urgent preemption so unprompted AI GetInCover never swallows the reply!
            if (owner.Audio.PlayExactRelativeClip(turn.Actor, turn.Wav, turn.Urgent || isFollowUpTurn, out float clipDur, activeSceneLabel))
            {
                LastScenePlayedAt = now;
                nextTurnAt = now + Mathf.Clamp(clipDur, 0.55f, 18.0f) + 0.34f;
                return true;
            }

            activeQueue.Clear();
            activeIsRescuePriority = false;
            return false;
        }

        /// <summary>
        /// Routes a completed battlefield revive (`rescuer` pulled up `rescued`) across the 964-clip
        /// `interactions-rescue.json` corpus:
        ///   1. Male Commander -> Playable Doll (`low` / `high` affinity 2-turn dialogue)
        ///   2. Playable Doll -> Male Commander (`low` / `high` affinity 2-turn protective dialogue)
        ///   3. Playable Doll -> Playable Doll (136 bespoke canonical Easter-egg pairs incl. 3-turn Phaetusa/Kuro,
        ///      falling back to 69x2 `generic_ally_rescue` 2-turn dialogue)
        ///   4. Half-Vanilla graceful single-turn fallback if one actor wears Vanilla Tarkov appearance.
        /// </summary>
        internal bool TryPlayRescueDialogue(Player rescuer, Player rescued)
        {
            if (rescuer == null || rescued == null || owner?.Audio == null)
                return false;

            // Never self-overlap an actively playing rescue exchange!
            if (activeIsRescuePriority && IsSequencePlaying)
                return false;

            string rescuerCid = owner.AudioChoice(rescuer)?.Character?.id ?? "";
            string rescuedCid = owner.AudioChoice(rescued)?.Character?.id ?? "";

            bool involvesLocal = rescuer.IsYourPlayer || rescued.IsYourPlayer;
            float now = Time.unscaledTime;
            string globalCdKey = involvesLocal ? "rescue_global_local" : "rescue_global_ai";
            float globalCdSec = involvesLocal ? 8.0f : 15.0f;
            string actorCdKey = involvesLocal
                ? ("rescue_actor_local:" + (rescuer.IsYourPlayer ? rescuedCid : rescuerCid))
                : ("rescue_actor_ai:" + rescuerCid);
            float actorCdSec = involvesLocal ? 24.0f : 38.0f;

            bool globalReady = !cooldowns.TryGetValue(globalCdKey, out float gAllow) || now >= gAllow;
            bool actorReady = string.IsNullOrEmpty(actorCdKey) || !cooldowns.TryGetValue(actorCdKey, out float aAllow) || now >= aAllow;
            if (!globalReady || !actorReady)
            {
                // The thanked rescuer replies once, and only if the patient's thanks actually played.
                if (!IsSequencePlaying && !owner.Audio.IsAnyFriendlySpeakingRightNow &&
                    owner.Audio.PlayCustomTrigger(rescued, "ThankYou", urgent: false) &&
                    rescued.IsYourPlayer && !rescuer.IsYourPlayer)
                    TacticalDirector?.QueueRescuerReply(rescuer, rescued);
                return false;
            }

            bool started = TryPlayRescueDialogueCore(rescuer, rescued, rescuerCid, rescuedCid);
            if (started)
            {
                cooldowns[globalCdKey] = now + globalCdSec;
                cooldowns[actorCdKey] = now + actorCdSec;
                if (!rescuer.IsYourPlayer && !rescued.IsYourPlayer)
                    TacticalDirector?.TryQueuePostRescuePraise(rescuer, rescued, 6.2f);
            }
            return started;
        }

        private bool TryPlayRescueDialogueCore(Player rescuer, Player rescued, string rescuerCid, string rescuedCid)
        {
            bool rescuerIsCmdr = string.Equals(rescuerCid, DollAffinityStore.CommanderCharId, StringComparison.Ordinal);
            bool rescuedIsCmdr = string.Equals(rescuedCid, DollAffinityStore.CommanderCharId, StringComparison.Ordinal);
            bool rescuerIsDoll = DollAffinityStore.IsPlayableDollId(rescuerCid);
            bool rescuedIsDoll = DollAffinityStore.IsPlayableDollId(rescuedCid);

            if (rescueManifest != null)
            {
                // 1. Male Commander rescues Playable Doll (strictly High -> Low fallback only; NEVER Low -> High!)
                if (rescuerIsCmdr && rescuedIsDoll &&
                    rescueManifest.cmdr_rescues_doll != null &&
                    rescueManifest.cmdr_rescues_doll.TryGetValue(rescuedCid, out var c2d) && c2d != null)
                {
                    bool high = DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(rescuedCid);
                    var firstTier = high ? c2d.high : c2d.low;
                    var secondTier = high ? c2d.low : null;
                    if (HasAllTurnsAudio(firstTier?.turns) && TryStartRescueSpecTurns(firstTier.turns, rescuer, rescuerCid, rescued, rescuedCid))
                        return true;
                    if (secondTier != null && HasAllTurnsAudio(secondTier.turns) && TryStartRescueSpecTurns(secondTier.turns, rescuer, rescuerCid, rescued, rescuedCid))
                        return true;
                }

                // 2. Playable Doll rescues Male Commander (strictly High -> Low fallback only; NEVER Low -> High!)
                if (rescuerIsDoll && rescuedIsCmdr &&
                    rescueManifest.doll_rescues_cmdr != null &&
                    rescueManifest.doll_rescues_cmdr.TryGetValue(rescuerCid, out var d2c) && d2c != null)
                {
                    bool high = DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(rescuerCid);
                    var firstTier = high ? d2c.high : d2c.low;
                    var secondTier = high ? d2c.low : null;
                    if (HasAllTurnsAudio(firstTier?.turns) && TryStartRescueSpecTurns(firstTier.turns, rescuer, rescuerCid, rescued, rescuedCid))
                        return true;
                    if (secondTier != null && HasAllTurnsAudio(secondTier.turns) && TryStartRescueSpecTurns(secondTier.turns, rescuer, rescuerCid, rescued, rescuedCid))
                        return true;
                }

                // 3. Playable Doll rescues Playable Doll (incl. local player wearing a Doll skin!)
                if (rescuerIsDoll && rescuedIsDoll)
                {
                    string pairKey = rescuerCid + "|" + rescuedCid;
                    if (easterRescueByPair.TryGetValue(pairKey, out var pairList) && pairList != null && pairList.Count > 0)
                    {
                        var readyPairs = pairList.Where(p => HasAllTurnsAudio(p?.turns)).ToList();
                        if (readyPairs.Count > 0)
                        {
                            int idx = NextShuffledIndex("rescue_pair:" + pairKey, readyPairs.Count);
                            var chosen = readyPairs[idx];
                            if (TryStartRescueSpecTurns(chosen.turns, rescuer, rescuerCid, rescued, rescuedCid))
                                return true;
                        }
                    }

                    if (rescueManifest.generic_ally_rescue != null &&
                        rescueManifest.generic_ally_rescue.TryGetValue(rescuerCid, out var genRescuer) &&
                        rescueManifest.generic_ally_rescue.TryGetValue(rescuedCid, out var genRescued) &&
                        !string.IsNullOrEmpty(genRescuer?.rescue_ally_wav) &&
                        !string.IsNullOrEmpty(genRescued?.rescued_by_ally_wav))
                    {
                        var genericTurns = new List<ScheduledTurn>(2)
                        {
                            new ScheduledTurn { Actor = rescuer, ExpectedCharId = rescuerCid, Wav = genRescuer.rescue_ally_wav, Urgent = true },
                            new ScheduledTurn { Actor = rescued, ExpectedCharId = rescuedCid, Wav = genRescued.rescued_by_ally_wav, Urgent = true }
                        };
                        if (StartTurnSequence(genericTurns, abortOnCombat: false, isRescuePriority: true, sceneLabel: "Interaction:Rescue"))
                            return true;
                    }
                }

                // 4. Half-Vanilla single-turn graceful support (one participant wears Vanilla Tarkov appearance)
                if (rescuedIsDoll && string.IsNullOrEmpty(rescuerCid) &&
                    rescueManifest.generic_ally_rescue != null &&
                    rescueManifest.generic_ally_rescue.TryGetValue(rescuedCid, out var soloRescued) &&
                    !string.IsNullOrEmpty(soloRescued?.rescued_by_ally_wav))
                {
                    var single = new List<ScheduledTurn>(1)
                    {
                        new ScheduledTurn { Actor = rescued, ExpectedCharId = rescuedCid, Wav = soloRescued.rescued_by_ally_wav, Urgent = true }
                    };
                    if (StartTurnSequence(single, abortOnCombat: false, isRescuePriority: true, sceneLabel: "Interaction:Rescue"))
                        return true;
                }

                if (rescuerIsDoll && string.IsNullOrEmpty(rescuedCid) &&
                    rescueManifest.generic_ally_rescue != null &&
                    rescueManifest.generic_ally_rescue.TryGetValue(rescuerCid, out var soloRescuer) &&
                    !string.IsNullOrEmpty(soloRescuer?.rescue_ally_wav))
                {
                    var single = new List<ScheduledTurn>(1)
                    {
                        new ScheduledTurn { Actor = rescuer, ExpectedCharId = rescuerCid, Wav = soloRescuer.rescue_ally_wav, Urgent = true }
                    };
                    if (StartTurnSequence(single, abortOnCombat: false, isRescuePriority: true, sceneLabel: "Interaction:Rescue"))
                        return true;
                }
            }

            // Fallback to interactions-v2 mutual_heal_healers / mutual_heal_thanks if rescueManifest unavailable
            var healMap = manifest?.doll_easter_eggs?.mutual_heal_healers;
            var thankMap = manifest?.doll_easter_eggs?.mutual_heal_thanks;
            var fbTurns = new List<ScheduledTurn>(2);
            if (rescuerIsDoll && healMap != null && healMap.TryGetValue(rescuerCid, out string hWav) && !string.IsNullOrEmpty(hWav))
                fbTurns.Add(new ScheduledTurn { Actor = rescuer, ExpectedCharId = rescuerCid, Wav = hWav, Urgent = true });
            if (rescuedIsDoll && thankMap != null && thankMap.TryGetValue(rescuedCid, out string tWav) && !string.IsNullOrEmpty(tWav))
                fbTurns.Add(new ScheduledTurn { Actor = rescued, ExpectedCharId = rescuedCid, Wav = tWav, Urgent = true });
            if (fbTurns.Count > 0)
                return StartTurnSequence(fbTurns, abortOnCombat: false, isRescuePriority: true, sceneLabel: "Interaction:Rescue");

            return false;
        }

        private bool TryStartRescueSpecTurns(TurnSpec[] specs, Player rescuer, string rescuerCid, Player rescued, string rescuedCid)
        {
            if (specs == null || specs.Length == 0) return false;
            var list = new List<ScheduledTurn>(specs.Length);
            for (int i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                if (s == null || string.IsNullOrEmpty(s.wav)) return false;
                string spk = s.SpeakerId;
                Player actor = null;
                if (string.Equals(spk, rescuerCid, StringComparison.Ordinal))
                    actor = rescuer;
                else if (string.Equals(spk, rescuedCid, StringComparison.Ordinal))
                    actor = rescued;
                if (actor == null) return false;
                list.Add(new ScheduledTurn
                {
                    Actor = actor,
                    ExpectedCharId = spk,
                    Wav = s.wav,
                    Urgent = true
                });
            }
            return StartTurnSequence(list, abortOnCombat: false, isRescuePriority: true, sceneLabel: "Interaction:Rescue");
        }
        #endregion

        #region Lifecycle & Periodic Raid Tick
        internal void ResetRaidState(GameWorld world)
        {
            trackedWorld = world;
            maxFriendlyCompanionsThisRaid = 0;
            activeQueue.Clear();
            nextTurnAt = 0f;
            cooldowns.Clear();
            ambientOpeners.Clear();
            raidStableAt = -1f;
            lastCombatAt = -999f;
            lastRedirectedInteractionAt = -999f;
            lastGenericSquadResponderCid = "";
            nextPatrolSceneAt = Time.unscaledTime + 30f;
            nextEnvPollAt = Time.unscaledTime + 12f;
            HandledDeploymentThisRaid = false;
            LastScenePlayedAt = -999f;
            mapBriefingPlayed = false;
            weatherEasterPlayed = false;
            nvgEasterPlayed = false;
            overweightEasterPlayed = false;
            lastNvgState = false;
            clutchEligibleUntilHealed = false;
            clutchEligibleUntilTime = 0f;
            consecutiveEmptyContainers = 0;
            trackedExfilPoint = null;
            exfilFinishAt = -1f;
            exfilFinal5sPlayed = false;
            exfilXpAwarded = false;
            bossSpottedIds.Clear();
            bossClashedIds.Clear();
            bossKilledIds.Clear();
            inspectedContainerIds.Clear();
            cmdrKillWindow.Clear();
            TacticalDirector?.ResetRaidState();
        }

        internal void NotifyCombatActivity()
        {
            lastCombatAt = Time.unscaledTime;
            if (activeAbortOnCombat && activeQueue.Count > 0)
                activeQueue.Clear();
            TacticalDirector?.NotifyCombatActivity();
        }

        internal void Tick(GameWorld world, Player main, bool isRaidSettled)
        {
            if (manifest == null || world == null || main == null) return;
            if (!Gfl2Ref.Same(world, trackedWorld))
                ResetRaidState(world);
            if (!isRaidSettled) return;

            float now = Time.unscaledTime;
            if (raidStableAt < 0f)
            {
                raidStableAt = now;
                lastNvgState = ReadLocalNvgOn(main);
                nextPatrolSceneAt = now + UnityEngine.Random.Range(68f, 92f);
                nextEnvPollAt = now + 11f;
            }

            // 1. Advance active multi-turn dialogue queue & Tactical Interactive Director relay queue
            if (activeQueue.Count > 0 && now >= nextTurnAt)
                PumpTurnQueue();
            TacticalDirector?.Tick(world, main, isRaidSettled);

            // 2. Exfiltration final 5-second countdown & survival Affinity XP award
            if (trackedExfilPoint != null && exfilFinishAt > 0f)
            {
                bool stillInside = (main.ExfiltrationPoint == trackedExfilPoint) ||
                                   (trackedExfilPoint.Entered != null && trackedExfilPoint.Entered.Contains(main));
                if (!stillInside)
                {
                    trackedExfilPoint = null;
                    exfilFinishAt = -1f;
                }
                else
                {
                    float rem = exfilFinishAt - now;
                    if (!exfilFinal5sPlayed && rem <= 5.3f && rem >= 2.0f && !IsSequencePlaying)
                    {
                        var snapEx = CaptureSquad(world, main);
                        if (snapEx.LocalIsCommander)
                        {
                            if (TryPlayCmdrEaster(main, "Exfil_Final5s", 90f))
                                exfilFinal5sPlayed = true;
                        }
                    }
                    if (!exfilXpAwarded && rem <= 0.8f)
                    {
                        exfilXpAwarded = true;
                        AwardSquadAffinityXp(world, main, 25);
                    }
                }
            }

            if (IsSequencePlaying) return;

            // 3. Environmental & Situational Easter Eggs (Map Briefing, NVG ON, Rain/Fog, Overweight)
            if (now >= nextEnvPollAt)
            {
                nextEnvPollAt = now + 2.5f;
                PollEnvironmentalEasterEggs(world, main, now);
            }

            if (IsSequencePlaying) return;

            // 4. Calm Patrol Multi-Turn Dialogue Scheduler (Solo-Duo Whispers / Golden Combos / Squad Patrol / 62 Doll Banter Pairs)
            if (now >= nextPatrolSceneAt)
            {
                if (now - lastCombatAt < 26.0f || (owner?.Audio != null && (owner.Audio.IsAnyFriendlySpeakingRightNow || now - owner.Audio.LastLocalVoiceActivityTime < 14.0f)))
                {
                    nextPatrolSceneAt = now + 18.0f;
                    return;
                }
                if (TryPlayCalmPatrolInteraction(world, main) || EchelonBanterEngine.TryTriggerInteractivePairCheckIn(main, null))
                    nextPatrolSceneAt = now + UnityEngine.Random.Range(98f, 140f);
                else
                    nextPatrolSceneAt = now + 45f;
            }
        }
        #endregion

        #region Deployment, Patrol, Combat, Heal & Exfil Handlers
        /// <summary>
        /// Converts raw solo muttering (`OnMutter` / `MumblePhrase` / calm idle) when squadmates are nearby (<= 34m)
        /// into purposeful multi-turn Commander-Teammate or Doll-Doll interactions on a clean, non-noisy cadence.
        /// </summary>
        internal bool TryTriggerNearbySquadInteraction(GameWorld world, Player main, Player initiator)
        {
            if (world == null || main == null || IsSequencePlaying)
                return false;
            if (raidStableAt < 0f || Time.unscaledTime - raidStableAt < 18.0f)
                return false;

            float now = Time.unscaledTime;
            if (now - lastCombatAt < 26.0f)
                return false;
            if (owner?.Audio != null && owner.Audio.IsAnyFriendlySpeakingRightNow)
                return false;
            if (now - LastScenePlayedAt < 68.0f || now - lastRedirectedInteractionAt < 68.0f)
                return false;

            if (TryPlayCalmPatrolInteraction(world, main) || EchelonBanterEngine.TryTriggerInteractivePairCheckIn(main, initiator))
            {
                lastRedirectedInteractionAt = now;
                nextPatrolSceneAt = Mathf.Max(nextPatrolSceneAt, now + UnityEngine.Random.Range(95f, 135f));
                return true;
            }
            return false;
        }

        internal bool TryHandleDeploymentGreeting(GameWorld world, Player main)
        {
            if (manifest == null || world == null || main == null) return false;
            var snap = CaptureSquad(world, main);

            // Mode A: Male Commander + Single Doll (`双人独处`) -> [低] 出击 or [高] 出击
            if (IsSoloDuoActive(in snap, out Player partner, out string partnerCid, out SoloDuoBuckets buckets))
            {
                bool isHigh = DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(partnerCid);
                var pool = isHigh ? buckets.deploy_high : buckets.deploy_low;
                if (TryStartDollCmdrBranch("deploy:" + partnerCid + ":" + isHigh, pool, main, partner, partnerCid, abortOnCombat: false, sceneLabel: "Interaction:Deploy"))
                {
                    HandledDeploymentThisRaid = true;
                    return true;
                }
            }

            // Mode B: Male Commander + >= 2 Alive Companions on Map -> AllHigh uses Covenant lines; AllLow or MixedMismatch uses standard tactical squad lines!
            if (snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1)
            {
                var affState = DollAffinityStore.Instance != null
                    ? DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)
                    : SquadAffinityState.AllLow;

                bool allHigh = (affState == SquadAffinityState.AllHigh);

                // Priority 1: Golden Combos (`C01..C27`)
                if (snap.AliveDollIds.Count >= 2 && TryStartMatchingGoldenCombo(in snap, allHigh, "deploy_combo", abortOnCombat: false, sceneLabel: "Interaction:Deploy"))
                {
                    HandledDeploymentThisRaid = true;
                    return true;
                }

                // Priority 2: 14 Canonical Commander Squads (`SQ-01..SQ-14`, tactical standard when !allHigh)
                if (!allHigh && snap.AliveDollIds.Count >= 2 && TryStartMatchingCanonicalSquad(in snap))
                {
                    HandledDeploymentThisRaid = true;
                    return true;
                }

                // Priority 3: Generic Multi-Doll Squad Command + 1 Single Closest Doll Reply (zero multi-reply chaos!)
                if (TryStartGenericCmdrSquadCall(in snap, allHigh ? "deploy_high" : "deploy_low", allHigh, abortOnCombat: false, sceneLabel: "Interaction:Deploy"))
                {
                    HandledDeploymentThisRaid = true;
                    return true;
                }
            }

            // Mode C: Pure-Doll Mode (`!LocalIsCommander`) + >= 3 Faction Dolls -> 12 Pure-Doll Faction Squads
            if (!snap.LocalIsCommander && snap.LocalIsDoll && snap.AliveDollIds.Count >= 3)
            {
                var affState = DollAffinityStore.Instance != null
                    ? DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)
                    : SquadAffinityState.AllLow;
                bool allHigh = (affState == SquadAffinityState.AllHigh);
                if (TryStartMatchingPureDollSquad(in snap, allHigh))
                {
                    HandledDeploymentThisRaid = true;
                    return true;
                }
            }

            return false;
        }

        private bool TryStartMatchingDollBanterPair(in SquadSnapshot snap)
        {
            if (manifest?.doll_banter_pairs == null || snap.AliveDollIds.Count < 2)
                return false;

            var matchingPairs = new List<(string Id, BranchSpec[] ReadyBranches)>(4);
            for (int i = 0; i < manifest.doll_banter_pairs.Length; i++)
            {
                var bp = manifest.doll_banter_pairs[i];
                if (bp?.dolls == null || bp.dolls.Length < 2 || bp.branches == null || bp.branches.Length == 0) continue;
                if (snap.DollMap.TryGetValue(bp.dolls[0], out Player pA) &&
                    snap.DollMap.TryGetValue(bp.dolls[1], out Player pB) &&
                    (pA.Position - pB.Position).sqrMagnitude <= 24f * 24f &&
                    (pA.Position - snap.Main.Position).sqrMagnitude <= 30f * 30f &&
                    (pB.Position - snap.Main.Position).sqrMagnitude <= 30f * 30f)
                {
                    var readyBr = bp.branches.Where(b => ReadyForAmbient(b?.turns)).ToArray();
                    if (readyBr.Length > 0)
                        matchingPairs.Add((bp.id, readyBr));
                }
            }
            if (matchingPairs.Count == 0)
                return false;

            int pIdx = NextShuffledIndex("banter_pair_select:" + string.Join(",", snap.AliveDollIds), matchingPairs.Count);
            var chosenPair = matchingPairs[pIdx];
            int bIdx = NextShuffledIndex("banter_branch:" + chosenPair.Id, chosenPair.ReadyBranches.Length);
            return TryStartMultiDollBranch(chosenPair.ReadyBranches[bIdx], in snap, abortOnCombat: true, sceneLabel: "Interaction:DollBanter");
        }

        private bool TryPlayCalmPatrolInteraction(GameWorld world, Player main)
        {
            var snap = CaptureSquad(world, main);
            if (snap.AliveFriendlyCompanions <= 0)
                return false;

            // 1. True Solo-Duo (`双人独处`: Commander + 1 Single Doll on the entire map, within 32m) -> Low Patrol Chats vs High Whispers
            if (IsSoloDuoActive(in snap, out Player partner, out string partnerCid, out SoloDuoBuckets buckets) &&
                (partner.Position - main.Position).sqrMagnitude <= 32f * 32f)
            {
                bool isHigh = DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(partnerCid);
                var pool = isHigh ? buckets.patrol_high : buckets.patrol_low;
                return TryStartDollCmdrBranch("patrol:" + partnerCid + ":" + isHigh, pool, main, partner, partnerCid, abortOnCombat: true, sceneLabel: "Interaction:Patrol");
            }

            // 2. Commander + >= 2 Alive Companions on Map -> alternate naturally between Golden Combos, Doll-Doll Banter Pairs (D01..D62), and Commander <-> Squad Check-ins!
            if (snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1)
            {
                var affState = DollAffinityStore.Instance != null
                    ? DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)
                    : SquadAffinityState.AllLow;

                bool allHigh = (affState == SquadAffinityState.AllHigh);
                float roll = UnityEngine.Random.value;
                if (snap.AliveDollIds.Count >= 2 && roll < 0.42f && TryStartMatchingGoldenCombo(in snap, allHigh, "patrol_combo", abortOnCombat: true, sceneLabel: "Interaction:Patrol"))
                    return true;
                if (snap.AliveDollIds.Count >= 2 && roll < 0.72f && TryStartMatchingDollBanterPair(in snap))
                    return true;
                if (TryStartGenericCmdrSquadCall(in snap, allHigh ? "patrol_high" : "patrol_low", allHigh, abortOnCombat: true, sceneLabel: "Interaction:SquadCall"))
                    return true;
                return snap.AliveDollIds.Count >= 2 && TryStartMatchingDollBanterPair(in snap);
            }

            // 3. Pure-Doll Mode (`!LocalIsCommander`) -> Pure-Doll Faction Squads or 62 Doll-to-Doll Banter Pairs!
            if (!snap.LocalIsCommander && snap.AliveDollIds.Count >= 2)
            {
                if (snap.AliveDollIds.Count >= 3 && UnityEngine.Random.value < 0.35f)
                {
                    var affState = DollAffinityStore.Instance != null
                        ? DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)
                        : SquadAffinityState.AllLow;
                    if (TryStartMatchingPureDollSquad(in snap, affState == SquadAffinityState.AllHigh))
                        return true;
                }
                if (TryStartMatchingDollBanterPair(in snap))
                    return true;
            }

            return false;
        }

        internal bool TryHandleExfilLocated(GameWorld world, Player main, ExfiltrationPoint point)
        {
            if (manifest == null || world == null || main == null) return false;

            if (point != null && point.Settings != null && point.Settings.ExfiltrationTime >= 5.5f)
            {
                trackedExfilPoint = point;
                exfilFinishAt = Time.unscaledTime + point.Settings.ExfiltrationTime;
                exfilFinal5sPlayed = false;
            }
            else
            {
                // Instant or short exfil -> award XP right away once per raid
                if (!exfilXpAwarded)
                {
                    exfilXpAwarded = true;
                    AwardSquadAffinityXp(world, main, 25);
                }
            }

            var snap = CaptureSquad(world, main);

            // True Solo-Duo High Affinity -> `[高] 归途` 2-turn promise! (Standard affinity Solo-Duo uses standard ExitLocated + companion reaction, NEVER plural crowd calls!)
            if (IsSoloDuoActive(in snap, out Player partner, out string partnerCid, out SoloDuoBuckets buckets))
            {
                if (DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(partnerCid))
                {
                    if (TryStartDollCmdrBranch("exfil:" + partnerCid, buckets.exfil_high, main, partner, partnerCid, abortOnCombat: false, urgent: true, sceneLabel: "Interaction:Exfil"))
                        return true;
                }
                return false;
            }

            // Multi-Companion Squad -> Squad Exfil Rally + 1 Doll Reply (AllHigh uses Covenant; AllLow/Mixed uses standard tactical!)
            if (snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1)
            {
                var affState = DollAffinityStore.Instance != null
                    ? DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)
                    : SquadAffinityState.AllLow;
                bool allHigh = (affState == SquadAffinityState.AllHigh);
                if (TryStartGenericCmdrSquadCall(in snap, allHigh ? "exfil_high" : "exfil_low", allHigh, abortOnCombat: false, urgent: true, sceneLabel: "Interaction:Exfil"))
                    return true;
            }

            return false;
        }

        internal bool TryHandleEnemySpotted(GameWorld world, Player main, Player enemy)
            => TryHandleEnemySpottedCore(world, main, enemy, null);

        private bool TryHandleEnemySpottedCore(GameWorld world, Player main, Player enemy, SquadSnapshot? captured)
        {
            if (manifest == null || world == null || main == null || enemy == null) return false;
            NotifyCombatActivity();

            string ePid = enemy.ProfileId ?? enemy.GetInstanceID().ToString();
            if (bossSpottedIds.Contains(ePid)) return false;

            var enemyChoice = owner?.AudioChoice(enemy);
            if (enemyChoice?.Character == null) return false; // Vanilla boss -> 100% silent here!

            // Only the synchronous damage fallback has already surveyed this squad.
            var snap = captured ?? CaptureSquad(world, main);

            // 1. Male Commander x 16 Enemy Bosses (`spot_wav`)
            if (snap.LocalIsCommander && manifest.cmdr_boss_encounters != null)
            {
                for (int i = 0; i < manifest.cmdr_boss_encounters.Length; i++)
                {
                    var cb = manifest.cmdr_boss_encounters[i];
                    if (cb == null || string.IsNullOrEmpty(cb.spot_wav)) continue;
                    if (!EnemyMatchesSpec(enemyChoice, cb.enemy_char_ids, cb.enemy_skin_id)) continue;

                    // When Commander deployed solo (0 companions on map), skip spot lines that shout team formation orders ("散开 / 别扎堆")
                    if (snap.TotalAliveFriendlyCompanionsMapWide == 0 &&
                        (cb.spot_wav.EndsWith("cb01_t1.wav", StringComparison.OrdinalIgnoreCase) ||
                         cb.spot_wav.EndsWith("cb03_t1.wav", StringComparison.OrdinalIgnoreCase)))
                    {
                        bossSpottedIds.Add(ePid);
                        break;
                    }

                    bossSpottedIds.Add(ePid);
                    var seq = new List<ScheduledTurn>(1)
                    {
                        new ScheduledTurn { Actor = main, ExpectedCharId = DollAffinityStore.CommanderCharId, Wav = cb.spot_wav, Urgent = true }
                    };
                    if (StartTurnSequence(seq, abortOnCombat: false))
                        return true;
                }
            }

            // 2. Playable Doll x 28 Enemy Boss Nemesis Encounters (`engage_turns`)
            if (manifest.doll_boss_nemesis != null)
            {
                for (int i = 0; i < manifest.doll_boss_nemesis.Length; i++)
                {
                    var nb = manifest.doll_boss_nemesis[i];
                    if (nb?.engage_turns == null || nb.engage_turns.Length == 0) continue;
                    if (!EnemyMatchesSpec(enemyChoice, nb.enemy_char_ids, nb.enemy_skin_id)) continue;
                    if (!snap.DollMap.TryGetValue(nb.doll_char_id, out Player dollActor)) continue;
                    if ((dollActor.Position - enemy.Position).sqrMagnitude > 54f * 54f) continue;

                    bossSpottedIds.Add(ePid);
                    bossClashedIds.Add(ePid);
                    var seq = new List<ScheduledTurn>(nb.engage_turns.Length);
                    for (int t = 0; t < nb.engage_turns.Length; t++)
                    {
                        var ts = nb.engage_turns[t];
                        bool isEnemySpeaker = string.Equals(ts.role, "enemy", StringComparison.Ordinal);
                        seq.Add(new ScheduledTurn
                        {
                            Actor = isEnemySpeaker ? enemy : dollActor,
                            ExpectedCharId = isEnemySpeaker ? null : nb.doll_char_id,
                            Wav = ts.wav,
                            Urgent = true
                        });
                    }
                    if (StartTurnSequence(seq, abortOnCombat: false))
                        return true;
                }
            }

            return false;
        }

        internal void NotifyHostileDamagedOrEngaged(GameWorld world, Player main, Player enemy)
        {
            if (manifest == null || world == null || main == null || enemy == null) return;
            NotifyCombatActivity();
            if (IsSequencePlaying) return;

            string ePid = enemy.ProfileId ?? enemy.GetInstanceID().ToString();
            var enemyChoice = owner?.AudioChoice(enemy);
            var snap = CaptureSquad(world, main);

            // 1. Commander x Boss mid-combat Clash (`clash_turns`: Commander taunt -> Boss retort!)
            if (enemyChoice?.Character != null && snap.LocalIsCommander && !bossClashedIds.Contains(ePid) && manifest.cmdr_boss_encounters != null)
            {
                for (int i = 0; i < manifest.cmdr_boss_encounters.Length; i++)
                {
                    var cb = manifest.cmdr_boss_encounters[i];
                    if (cb?.clash_turns == null || cb.clash_turns.Length == 0) continue;
                    if (!EnemyMatchesSpec(enemyChoice, cb.enemy_char_ids, cb.enemy_skin_id)) continue;
                    if ((main.Position - enemy.Position).sqrMagnitude > 48f * 48f) continue;

                    // Skip squad focus-fire clash ("优先集火那台重甲首领机！") when Commander is fighting solo with 0 teammates
                    if (snap.TotalAliveFriendlyCompanionsMapWide == 0 &&
                        cb.clash_turns.Any(ct => ct?.wav != null && ct.wav.EndsWith("cb14_t2.wav", StringComparison.OrdinalIgnoreCase)))
                    {
                        bossClashedIds.Add(ePid);
                        break;
                    }

                    bossSpottedIds.Add(ePid);
                    bossClashedIds.Add(ePid);
                    var seq = new List<ScheduledTurn>(cb.clash_turns.Length);
                    for (int t = 0; t < cb.clash_turns.Length; t++)
                    {
                        var ts = cb.clash_turns[t];
                        bool isCmdr = string.Equals(ts.speaker, "cmdr", StringComparison.Ordinal);
                        seq.Add(new ScheduledTurn
                        {
                            Actor = isCmdr ? main : enemy,
                            ExpectedCharId = isCmdr ? DollAffinityStore.CommanderCharId : null,
                            Wav = ts.wav,
                            Urgent = true
                        });
                    }
                    if (StartTurnSequence(seq, abortOnCombat: false))
                        return;
                }
            }

            // 2. Doll x Boss Nemesis Engage if combat started before visual spot scan caught them
            if (enemyChoice?.Character != null && !bossClashedIds.Contains(ePid))
            {
                if (TryHandleEnemySpottedCore(world, main, enemy, snap))
                    return;
            }

            // 3. Multi-Doll Squad Combat Rally (`combat_low` / `combat_high` — strictly >= 2 alive companions on map!)
            if (snap.LocalIsCommander && snap.TotalAliveFriendlyCompanionsMapWide >= 2 && snap.AliveDollIds.Count >= 1 && CheckAndSetCooldown("squad_combat_call", 115f))
            {
                var affState = DollAffinityStore.Instance != null
                    ? DollAffinityStore.Instance.EvaluateSquadConsistency(snap.AliveDollIds)
                    : SquadAffinityState.AllLow;
                bool allHigh = (affState == SquadAffinityState.AllHigh);
                TryStartGenericCmdrSquadCall(in snap, allHigh ? "combat_high" : "combat_low", allHigh, abortOnCombat: false, urgent: false, sceneLabel: "Interaction:Combat");
            }
        }

        internal bool TryHandleEnemyKilled(GameWorld world, Player main, Player victim, IPlayer aggressor, EBodyPart bodyPart)
        {
            if (manifest == null || world == null || main == null || victim == null || aggressor == null)
                return false;
            NotifyCombatActivity();

            var snap = CaptureSquad(world, main);
            bool killedByLocal = string.Equals(aggressor.ProfileId, main.ProfileId, StringComparison.Ordinal);
            if (!killedByLocal && !SquadVoiceFilter50.IsCompanion(owner, main,
                SquadVoiceFilter50.ResolveAggressor(world, aggressor))) return false;

            // Organic raid XP (+4 XP per co-op enemy kill to alive nearby GFL2 doll companions)
            AwardSquadAffinityXp(world, main, 4);

            // Count every real local kill, including those during an existing line.
            // Suppress overlaps, but never let a teammate's kill advance the count.
            float killTime = Time.unscaledTime;
            if (snap.LocalIsCommander && killedByLocal)
            {
                while (cmdrKillWindow.Count > 0 && killTime - cmdrKillWindow.Peek() > 32f)
                    cmdrKillWindow.Dequeue();
                cmdrKillWindow.Enqueue(killTime);
            }
            string vPid = victim.ProfileId ?? victim.GetInstanceID().ToString();
            var victimChoice = owner?.AudioChoice(victim);

            // Priority 1: Boss Execution (`kill_wav`) — Doll Nemesis (`B01..B28`) or Commander Boss (`CB01..CB16`)!
            if (victimChoice?.Character != null && !bossKilledIds.Contains(vPid))
            {
                if (manifest.doll_boss_nemesis != null)
                {
                    for (int i = 0; i < manifest.doll_boss_nemesis.Length; i++)
                    {
                        var nb = manifest.doll_boss_nemesis[i];
                        if (nb == null || string.IsNullOrEmpty(nb.kill_wav)) continue;
                        if (!EnemyMatchesSpec(victimChoice, nb.enemy_char_ids, nb.enemy_skin_id)) continue;
                        if (!snap.DollMap.TryGetValue(nb.doll_char_id, out Player dollActor)) continue;
                        if (aggressor.ProfileId != dollActor.ProfileId) continue;

                        bossKilledIds.Add(vPid);
                        var seq = new List<ScheduledTurn>(1)
                        {
                            new ScheduledTurn { Actor = dollActor, ExpectedCharId = nb.doll_char_id, Wav = nb.kill_wav, Urgent = true }
                        };
                        if (StartTurnSequence(seq, abortOnCombat: false))
                            return true;
                    }
                }

                if (snap.LocalIsCommander && killedByLocal && manifest.cmdr_boss_encounters != null)
                {
                    for (int i = 0; i < manifest.cmdr_boss_encounters.Length; i++)
                    {
                        var cb = manifest.cmdr_boss_encounters[i];
                        if (cb == null || string.IsNullOrEmpty(cb.kill_wav)) continue;
                        if (!EnemyMatchesSpec(victimChoice, cb.enemy_char_ids, cb.enemy_skin_id)) continue;

                        bossKilledIds.Add(vPid);
                        var seq = new List<ScheduledTurn>(1)
                        {
                            new ScheduledTurn { Actor = main, ExpectedCharId = DollAffinityStore.CommanderCharId, Wav = cb.kill_wav, Urgent = true }
                        };
                        if (StartTurnSequence(seq, abortOnCombat: false))
                            return true;
                    }
                }
            }

            // Priority 2: High Affinity Solo-Duo Co-op Kill (`[高] 协力` — strictly True Solo-Duo only; never leak 1-on-1 whispers into multi-doll squads!)
            if (!IsSequencePlaying && snap.LocalIsCommander && snap.AliveDollIds.Count == 1 && DollAffinityStore.Instance != null)
            {
                if (IsSoloDuoActive(in snap, out Player partner, out string partnerCid, out SoloDuoBuckets buckets))
                {
                    if ((killedByLocal || aggressor.ProfileId == partner.ProfileId) && DollAffinityStore.Instance.IsHighAffinity(partnerCid) &&
                        (partner.Position - main.Position).sqrMagnitude <= 30f * 30f &&
                        UnityEngine.Random.value <= 0.58f &&
                        CheckAndSetCooldown("coop_kill:" + partnerCid, 48f))
                    {
                        if (TryStartDollCmdrBranch("coop_kill:" + partnerCid, buckets.coop_kill_high, main, partner, partnerCid, abortOnCombat: false, sceneLabel: "Interaction:CoopKill"))
                            return true;
                    }
                }
            }

            // Priority 3: Male Commander Solo Combat Easter Eggs (5-Kill Streak & >95m Long Headshot)
            if (snap.LocalIsCommander && killedByLocal && !IsSequencePlaying)
            {
                float distSqr = (main.Position - victim.Position).sqrMagnitude;
                bool farHeadshot = bodyPart == EBodyPart.Head && distSqr >= 95f * 95f;
                if (cmdrKillWindow.Count >= 5)
                {
                    cmdrKillWindow.Clear();
                    if (TryPlayCmdrEaster(main, "KillStreak_5", 120f, VoiceFacts.Streak | (farHeadshot ? VoiceFacts.Headshot : VoiceFacts.None)))
                        return true;
                }

                if (farHeadshot)
                {
                    if (TryPlayCmdrEaster(main, "LongHeadshot", 75f, VoiceFacts.Headshot))
                        return true;
                }
            }

            return false;
        }

        internal void NotifyLocalPlayerDamaged(GameWorld world, Player main, float actualHpLoss, float postCommonNorm)
        {
            if (manifest == null || world == null || main == null) return;
            NotifyCombatActivity();

            if (postCommonNorm <= 0.36f)
            {
                clutchEligibleUntilHealed = true;
                clutchEligibleUntilTime = Time.unscaledTime + 75f;
            }

            // Protective Fury: True Solo-Duo uses `[高] 护主` 2-turn exchange; Multi-Doll / Standard-Affinity routes cleanly to `Protect_Commander`!
            if (actualHpLoss >= 14f && !IsSequencePlaying)
            {
                var snap = CaptureSquad(world, main);
                if (IsSoloDuoActive(in snap, out Player partner, out string partnerCid, out SoloDuoBuckets buckets))
                {
                    if (DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(partnerCid) &&
                        (partner.Position - main.Position).sqrMagnitude <= 30f * 30f &&
                        CheckAndSetCooldown("protect_cmdr:" + partnerCid, 52f))
                    {
                        if (TryStartDollCmdrBranch("protect_cmdr:" + partnerCid, buckets.protect_cmdr_high, main, partner, partnerCid, abortOnCombat: false, urgent: true, sceneLabel: "Interaction:ProtectCmdr"))
                            return;
                    }
                }

                if (actualHpLoss >= 18f && snap.AliveDollIds.Count >= 1)
                    TacticalDirector?.TryTriggerProtectCommander(world, main);
            }
        }

        internal bool TryHandleStartHeal(GameWorld world, Player main)
        {
            if (manifest == null || world == null || main == null || IsSequencePlaying) return false;
            float now = Time.unscaledTime;
            var snap = CaptureSquad(world, main);

            // 1. Clutch Post-Combat Near-Death Survival Heal Easter Egg!
            if (clutchEligibleUntilHealed && now <= clutchEligibleUntilTime && now - lastCombatAt >= 3.5f)
            {
                clutchEligibleUntilHealed = false;
                if (snap.LocalIsCommander)
                {
                    if (TryPlayCmdrEaster(main, "Clutch_Survival", 95f))
                        return true;
                }
                else if (TryPlayDollCategoryEaster(in snap, "Clutch_Survival", 95f))
                {
                    return true;
                }
            }

            // Starting a self-heal is not proof of assistance. Field care is
            // announced only by the successful medic hook, using the actual pair.
            return false;
        }

        internal bool TryPlayFieldCare(Player medic, Player patient)
        {
            var de = manifest?.doll_easter_eggs;
            if (de == null || IsSequencePlaying || medic == null || patient == null || Gfl2Ref.Same(medic, patient) ||
                owner?.Audio == null || owner.Audio.IsAnyFriendlySpeakingRightNow) return false;
            string giver = owner.AudioChoice(medic)?.Character?.id;
            string receiver = owner.AudioChoice(patient)?.Character?.id;
            if (!DollAffinityStore.IsPlayableDollId(giver)) return false;
            var turns = new List<ScheduledTurn>(2);
            if (de.mutual_heal_healers != null && de.mutual_heal_healers.TryGetValue(giver, out var care) &&
                !string.IsNullOrEmpty(care))
                turns.Add(new ScheduledTurn { Actor = medic, ExpectedCharId = giver, Wav = care });
            if (DollAffinityStore.IsPlayableDollId(receiver) && de.mutual_heal_thanks != null &&
                de.mutual_heal_thanks.TryGetValue(receiver, out var thanks) && !string.IsNullOrEmpty(thanks))
                turns.Add(new ScheduledTurn { Actor = patient, ExpectedCharId = receiver, Wav = thanks });
            if (turns.Count == 0 || (cooldowns.TryGetValue("mutual_heal", out var until) && Time.unscaledTime < until))
                return false;
            if (!StartTurnSequence(turns, abortOnCombat: true, sceneLabel: "Interaction:FieldCare")) return false;
            cooldowns["mutual_heal"] = Time.unscaledTime + 65f;
            return true;
        }
        internal bool TryHandleItemFound(GameWorld world, Player main, Item item)
        {
            if (manifest == null || world == null || main == null || item == null)
                return false;

            consecutiveEmptyContainers = 0; // Finding a real item resets empty-container streak
            if (IsSequencePlaying) return false;
            string cat = VoiceSceneRules.LootCategory(item.TemplateId.ToString(), out var facts);
            if (cat == null) return false;

            var snap = CaptureSquad(world, main);

            // If a matching GFL2 Doll has a duo/solo loot reaction (`Ksenia+Mosin`, `Peri+Clukay`, `Harpsy`, `Lind`, `Cheeta`, `Colphne`, `Florence`, etc.), let them react or Commander react!
            if (cat == "Loot_Gold" && manifest.doll_easter_eggs?.duo_loot_gold != null && (!cooldowns.TryGetValue("loot_gold_duo", out float until) || Time.unscaledTime >= until))
            {
                for (int i = 0; i < manifest.doll_easter_eggs.duo_loot_gold.Length; i++)
                {
                    var dg = manifest.doll_easter_eggs.duo_loot_gold[i];
                    if (dg?.turns == null || dg.turns.Length < 2) continue;
                    if (!VoiceSceneRules.Eligible(dg.turns[0]?.wav, facts) ||
                        !VoiceSceneRules.Eligible(dg.turns[1]?.wav, facts)) continue;
                    if (snap.DollMap.TryGetValue(dg.finder, out Player pFinder) &&
                        snap.DollMap.TryGetValue(dg.partner, out Player pPartner) &&
                        (pFinder.Position - pPartner.Position).sqrMagnitude <= 20f * 20f)
                    {
                        var seq = new List<ScheduledTurn>(2)
                        {
                            new ScheduledTurn { Actor = pFinder, ExpectedCharId = dg.finder, Wav = dg.turns[0].wav },
                            new ScheduledTurn { Actor = pPartner, ExpectedCharId = dg.partner, Wav = dg.turns[1].wav }
                        };
                        if (StartTurnSequence(seq, abortOnCombat: true))
                        {
                            cooldowns["loot_gold_duo"] = Time.unscaledTime + 55f;
                            return true;
                        }
                    }
                }
            }

            if (snap.LocalIsCommander && (snap.AliveDollIds.Count == 0 || UnityEngine.Random.value < 0.65f))
            {
                if (TryPlayCmdrEaster(main, cat, 38f, facts))
                    return true;
            }

            return TryPlayDollCategoryEaster(in snap, cat, 38f, facts);
        }
        #endregion

        #region Internal Helpers & Extra Harmony Postfixes
        private void PollEnvironmentalEasterEggs(GameWorld world, Player main, float now)
        {
            if (now - lastCombatAt < 10f) return;
            var snap = CaptureSquad(world, main);

            // 1. Male Commander 9-Map Entry Briefing (waits until deployment greeting completes + 9s settle so escorts are spawned & ready to reply!)
            if (!mapBriefingPlayed &&
                WardrobeVoiceEvents.HasDeploymentGreetingCompleted &&
                (now - WardrobeVoiceEvents.DeploymentGreetingCompletedAt) >= 9.0f &&
                (now - raidStableAt) <= 85f &&
                snap.LocalIsCommander)
            {
                mapBriefingPlayed = true;
                string mapKey = MapLocationIdToBriefingKey(world.LocationId);
                if (!string.IsNullOrEmpty(mapKey) && TryPlayCmdrEaster(main, mapKey, 999f))
                    return;
            }

            // 2. NVG Toggled ON (`Night_NVG`)
            bool curNvg = ReadLocalNvgOn(main);
            var nightSky = TOD_Sky.Instance;
            bool night = (nightSky != null && nightSky.SunDirection.y < -0.08f) ||
                string.Equals(world.LocationId, "factory4_night", StringComparison.OrdinalIgnoreCase);
            var vision = VoiceFacts.NVG | (night ? VoiceFacts.Night : VoiceFacts.None);
            if (curNvg && !lastNvgState && !nvgEasterPlayed)
            {
                nvgEasterPlayed = true;
                lastNvgState = true;
                if (snap.LocalIsCommander && TryPlayCmdrEaster(main, "Night_NVG", 180f, vision))
                    return;
                if (TryPlayDollCategoryEaster(in snap, "Night_NVG", 180f, vision))
                    return;
            }
            lastNvgState = curNvg;

            // Also allow Night_NVG once in pitch-black night raids for Night-specialist dolls even without NVGs (~32s in)
            if (!nvgEasterPlayed && now - raidStableAt >= 32f && !snap.LocalIsCommander)
            {
                if (night)
                {
                    nvgEasterPlayed = true;
                    if (TryPlayDollCategoryEaster(in snap, "Night_NVG", 300f, VoiceFacts.Night))
                        return;
                }
            }

            // 3. Heavy Rain / Dense Fog Weather (`Weather_RainFog` / `Weather_Rain`, ~26s into raid)
            if (!weatherEasterPlayed && now - raidStableAt >= 26f)
            {
                var curve = WeatherController.Instance?.WeatherCurve;
                var sky = curve != null ? VoiceSceneRules.Weather(curve.Rain, curve.Fog, world.LocationId) : VoiceFacts.None;
                if (sky != VoiceFacts.None)
                {
                    if ((snap.LocalIsCommander && TryPlayCmdrEaster(main, "Weather_RainFog", 300f, sky)) ||
                        ((sky & VoiceFacts.Rain) != 0 && TryPlayDollCategoryEaster(in snap, "Weather_Rain", 300f, sky)))
                    {
                        weatherEasterPlayed = true;
                        return;
                    }
                }
            }

            // 4. Heavy Overweight (`>= 53kg`) for Male Commander
            if (!overweightEasterPlayed && snap.LocalIsCommander && now - raidStableAt >= 35f)
            {
                float weightKg = main.Physical != null ? main.Physical.PreviousWeight : 0f;
                if (weightKg >= 53f)
                {
                    overweightEasterPlayed = true;
                    TryPlayCmdrEaster(main, "Overweight", 300f);
                }
            }
        }

        private static string MapLocationIdToBriefingKey(string locationId)
        {
            if (string.IsNullOrEmpty(locationId)) return null;
            string loc = locationId.ToLowerInvariant();
            if (loc.Contains("sandbox") || loc.Contains("groundzero")) return "Map_GroundZero";
            if (loc.Contains("factory")) return "Map_Factory";
            if (loc.Contains("woods")) return "Map_Woods";
            if (loc == "bigmap" || loc.Contains("custom")) return "Map_Customs";
            if (loc.Contains("interchange")) return "Map_Interchange";
            if (loc.Contains("streets") || loc.Contains("tarkovstreets")) return "Map_Streets";
            if (loc.Contains("laboratory") || loc == "labs") return "Map_Labs";
            if (loc.Contains("rezerv") || loc.Contains("reserve")) return "Map_Reserve";
            if (loc.Contains("shoreline")) return "Map_Shoreline";
            if (loc.Contains("lighthouse")) return "Map_Lighthouse";
            return null;
        }

        private static bool ReadLocalNvgOn(Player main)
        {
            try
            {
                var headItem = main?.Inventory?.Equipment?.GetSlot(EquipmentSlot.Headwear)?.ContainedItem;
                if (headItem == null) return false;
                var nvg = headItem.GetItemComponentsInChildren<NightVisionComponent>().FirstOrDefault();
                return nvg?.Togglable != null && nvg.Togglable.On;
            }
            catch { return false; }
        }

        private bool TryPlayCmdrEaster(Player main, string key, float cooldownSec, VoiceFacts facts = VoiceFacts.None)
        {
            if (manifest?.cmdr_easter_eggs == null || !manifest.cmdr_easter_eggs.TryGetValue(key, out var wavs) || wavs == null || wavs.Length == 0)
                return false;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            bool soloNoCompanions = false;
            if (world != null && main != null)
            {
                var snap = CaptureSquad(world, main);
                // The planned squad size is for affinity/duo rules, not for
                // addressing escorts that never arrived or have died.
                soloNoCompanions = snap.TotalAliveFriendlyCompanionsMapWide == 0;
            }
            var readyWavs = wavs.Where(w =>
                HasWavAudio(w) && VoiceSceneRules.Eligible(w, facts) &&
                (!soloNoCompanions || !w.EndsWith("map_groundzero_01.wav", StringComparison.OrdinalIgnoreCase))).ToArray();
            if (readyWavs.Length == 0 || !CheckAndSetCooldown("cmdr_easter:" + key, cooldownSec))
                return false;
            int idx = NextShuffledIndex("cmdr_easter:" + key, readyWavs.Length);
            var seq = new List<ScheduledTurn>(2)
            {
                new ScheduledTurn { Actor = main, ExpectedCharId = DollAffinityStore.CommanderCharId, Wav = readyWavs[idx], Urgent = false }
            };

            // Solo-to-Interactive Upgrade: if any alive GFL2 doll is within range, seamlessly append a contextual Turn-2 Doll Reply!
            if (world != null && TacticalDirector != null &&
                TacticalDirector.TryResolveCompanionTurnForCmdrEaster(world, main, key, out Player replyDoll, out string replyCid, out string replyWav, facts))
            {
                seq.Add(new ScheduledTurn { Actor = replyDoll, ExpectedCharId = replyCid, Wav = replyWav, Urgent = false });
            }

            bool abortOnCombat = !key.StartsWith("Map_", StringComparison.OrdinalIgnoreCase) &&
                                 key != "KillStreak_5" && key != "LongHeadshot" && key != "Exfil_Final5s";
            return StartTurnSequence(seq, abortOnCombat: abortOnCombat, sceneLabel: "Interaction:CmdrEaster:" + key);
        }

        private bool TryPlayDollCategoryEaster(in SquadSnapshot snap, string category, float cooldownSec, VoiceFacts facts = VoiceFacts.None)
        {
            if (manifest?.doll_easter_eggs?.solo_by_category == null) return false;
            if (!manifest.doll_easter_eggs.solo_by_category.TryGetValue(category, out var byDoll) || byDoll == null)
                return false;

            var candidates = new List<(Player Actor, string Cid, string[] Wavs)>(4);
            foreach (var kv in snap.DollMap)
            {
                if (byDoll.TryGetValue(kv.Key, out var wavs) && wavs != null && wavs.Length > 0)
                {
                    var ready = wavs.Where(w => HasWavAudio(w) && VoiceSceneRules.Eligible(w, facts)).ToArray();
                    if (ready.Length > 0)
                        candidates.Add((kv.Value, kv.Key, ready));
                }
            }
            if (candidates.Count == 0 || !CheckAndSetCooldown("doll_easter:" + category, cooldownSec))
                return false;

            int cIdx = NextShuffledIndex("doll_easter_who:" + category, candidates.Count);
            var picked = candidates[cIdx];
            int wIdx = NextShuffledIndex("doll_easter_wav:" + category + ":" + picked.Cid, picked.Wavs.Length);
            var seq = new List<ScheduledTurn>(1)
            {
                new ScheduledTurn { Actor = picked.Actor, ExpectedCharId = picked.Cid, Wav = picked.Wavs[wIdx], Urgent = false }
            };
            return StartTurnSequence(seq, abortOnCombat: true);
        }

        private bool TryStartDollCmdrBranch(string deckKey, BranchSpec[] branches, Player cmdr, Player doll, string dollCid, bool abortOnCombat, bool urgent = false, string sceneLabel = "Interaction:Patrol")
        {
            if (branches == null || branches.Length == 0 || cmdr == null || doll == null) return false;
            bool ambient = IsAmbientScene(sceneLabel);
            var readyBranches = branches.Where(b => ambient ? ReadyForAmbient(b?.turns) : HasAllTurnsAudio(b?.turns)).ToArray();
            if (readyBranches.Length == 0) return false;
            int idx = NextShuffledIndex(deckKey, readyBranches.Length);
            var br = readyBranches[idx];
            if (br?.turns == null || br.turns.Length == 0) return false;

            var seq = new List<ScheduledTurn>(br.turns.Length);
            for (int i = 0; i < br.turns.Length; i++)
            {
                var t = br.turns[i];
                bool isCmdr = string.Equals(t.SpeakerId, DollAffinityStore.CommanderCharId, StringComparison.Ordinal);
                if (!isCmdr && t.SpeakerId != dollCid) return false;
                seq.Add(new ScheduledTurn
                {
                    Actor = isCmdr ? cmdr : doll,
                    ExpectedCharId = isCmdr ? DollAffinityStore.CommanderCharId : dollCid,
                    Wav = t.wav,
                    Urgent = urgent && i == 0
                });
            }
            return StartTurnSequence(seq, abortOnCombat, sceneLabel: sceneLabel);
        }

        private bool TryStartMultiDollBranch(BranchSpec br, in SquadSnapshot snap, bool abortOnCombat, bool urgent = false, string sceneLabel = "Interaction:Patrol")
        {
            if (!HasAllTurnsAudio(br?.turns)) return false;
            if (br.required_dolls != null)
            {
                for (int i = 0; i < br.required_dolls.Length; i++)
                {
                    if (!snap.DollMap.ContainsKey(br.required_dolls[i]))
                        return false;
                }
            }

            var seq = new List<ScheduledTurn>(br.turns.Length);
            for (int i = 0; i < br.turns.Length; i++)
            {
                var t = br.turns[i];
                Player actor;
                if (string.Equals(t.SpeakerId, DollAffinityStore.CommanderCharId, StringComparison.Ordinal))
                {
                    if (!snap.LocalIsCommander) return false;
                    actor = snap.Main;
                }
                else if (!snap.DollMap.TryGetValue(t.SpeakerId, out actor))
                {
                    return false;
                }
                seq.Add(new ScheduledTurn
                {
                    Actor = actor,
                    ExpectedCharId = t.SpeakerId,
                    Wav = t.wav,
                    Urgent = urgent && i == 0
                });
            }
            return StartTurnSequence(seq, abortOnCombat, sceneLabel: sceneLabel);
        }

        private bool TryStartMatchingGoldenCombo(in SquadSnapshot snap, bool allHigh, string stageTag, bool abortOnCombat, string sceneLabel = "Interaction:Patrol")
        {
            if (manifest?.golden_combos == null) return false;
            // Standard formations contain deployment orders. Don't reissue those in idle patrol.
            if (!allHigh && sceneLabel == "Interaction:Patrol") return false;
            var matches = new List<(string Id, BranchSpec Branch)>(4);
            for (int i = 0; i < manifest.golden_combos.Length; i++)
            {
                var cg = manifest.golden_combos[i];
                var arr = allHigh ? cg?.high_branches : cg?.low_branches;
                if (arr == null || arr.Length == 0) continue;
                for (int b = 0; b < arr.Length; b++)
                {
                    var br = arr[b];
                    if (br?.required_dolls == null || br.required_dolls.Length == 0 || !ReadyForAmbient(br.turns)) continue;
                    bool ok = true;
                    for (int r = 0; r < br.required_dolls.Length; r++)
                    {
                        if (!snap.DollMap.ContainsKey(br.required_dolls[r])) { ok = false; break; }
                    }
                    if (ok) matches.Add((cg.id, br));
                }
            }
            if (matches.Count == 0) return false;
            int maxSize = matches.Max(m => m.Branch.required_dolls.Length);
            var best = matches.Where(m => m.Branch.required_dolls.Length == maxSize).ToList();
            int idx = NextShuffledIndex(stageTag + ":" + allHigh + ":" + best[0].Id, best.Count);
            return TryStartMultiDollBranch(best[idx].Branch, in snap, abortOnCombat, sceneLabel: sceneLabel);
        }

        private bool TryStartMatchingCanonicalSquad(in SquadSnapshot snap)
        {
            if (manifest?.canonical_cmdr_squads == null) return false;
            for (int i = 0; i < manifest.canonical_cmdr_squads.Length; i++)
            {
                var sq = manifest.canonical_cmdr_squads[i];
                if (sq?.required_dolls == null || !ReadyForAmbient(sq.turns)) continue;
                bool ok = true;
                for (int r = 0; r < sq.required_dolls.Length; r++)
                {
                    if (!snap.DollMap.ContainsKey(sq.required_dolls[r])) { ok = false; break; }
                }
                if (!ok) continue;
                var br = new BranchSpec { required_dolls = sq.required_dolls, turns = sq.turns };
                if (TryStartMultiDollBranch(br, in snap, abortOnCombat: true, sceneLabel: "Interaction:Deploy"))
                    return true;
            }
            return false;
        }

        private bool TryStartMatchingPureDollSquad(in SquadSnapshot snap, bool allHigh)
        {
            if (manifest?.pure_doll_squads == null) return false;
            for (int i = 0; i < manifest.pure_doll_squads.Length; i++)
            {
                var pds = manifest.pure_doll_squads[i];
                var arr = allHigh ? pds?.high_branches : pds?.low_branches;
                if (arr == null || arr.Length == 0) continue;
                var valid = new List<BranchSpec>(2);
                for (int b = 0; b < arr.Length; b++)
                {
                    var br = arr[b];
                    if (br?.required_dolls == null || !ReadyForAmbient(br.turns)) continue;
                    bool ok = true;
                    for (int r = 0; r < br.required_dolls.Length; r++)
                    {
                        if (!snap.DollMap.ContainsKey(br.required_dolls[r])) { ok = false; break; }
                    }
                    if (ok) valid.Add(br);
                }
                if (valid.Count > 0)
                {
                    int idx = NextShuffledIndex("pure_squad:" + pds.id + ":" + allHigh, valid.Count);
                    if (TryStartMultiDollBranch(valid[idx], in snap, abortOnCombat: true, sceneLabel: "Interaction:Patrol"))
                        return true;
                }
            }
            return false;
        }

        private static string SquadCallReplyKind(string call)
        {
            string name = Path.GetFileNameWithoutExtension(call);
            if (name.StartsWith("cmdr_deploy_", StringComparison.Ordinal)) return "Formation";
            if (name.StartsWith("cmdr_combat_", StringComparison.Ordinal)) return "Assault";
            if (name.StartsWith("cmdr_exfil_", StringComparison.Ordinal)) return "ExitLocated";
            switch (name)
            {
                case "cmdr_patrol_low_02":
                case "cmdr_patrol_low_03": return "Defense";
                case "cmdr_patrol_high_03": return "Cmd_GoodWork";
                case "cmdr_patrol_high_01":
                case "cmdr_patrol_high_04": return "Together";
                default: return "QuickAck";
            }
        }

        private static bool SquadReplyCastPresent(string wav, IList<string> members)
        {
            // Some high-affinity responses explicitly name the companions beside them.
            switch (wav)
            {
                case "interactions/squad/doll_high/alva_01.wav":
                    return members.Contains("gfl2.voymastina.cn29186") && members.Contains("gfl2.koleda.cn29186");
                case "interactions/squad/doll_high/asteria_01.wav":
                    return members.Contains("gfl2.robella.cn29186") && members.Contains("gfl2.soppo.cn29186");
                case "interactions/squad/doll_high/cheyanne_01.wav": return members.Contains("gfl2.zhaohui.cn29186");
                case "interactions/squad/doll_high/voymastina_01.wav": return members.Contains("gfl2.alva.cn29186");
                default: return true;
            }
        }

        private string PickSquadCallReply(Player actor, string cid, string kind, bool high, IList<string> members)
        {
            var director = TacticalDirector;
            if (kind == "ExitLocated")
                return owner.Audio.TryPickReadyVoiceBankClip(actor, "ExitLocated", "Roger");
            if (kind == "Formation" || kind == "Together")
            {
                var sg = manifest.squad_generic;
                string Choose(Dictionary<string, string[]> byDoll, string tier)
                {
                    if (byDoll == null || !byDoll.TryGetValue(cid, out var files) || files == null) return null;
                    var available = files.Where(w => HasWavAudio(w) && SquadReplyCastPresent(w, members)).ToArray();
                    if (available.Length == 0) return null;
                    return available[NextShuffledIndex("squad_reply:" + cid + ":" + tier, available.Length)];
                }
                var line = high ? Choose(sg.doll_replies_high, "high") : null;
                if (line == null && kind == "Formation") line = Choose(sg.doll_replies_low, "low");
                if (line != null || kind == "Together") return line;
                kind = "Cmd_GreetingOrReady";
            }
            string reply = null;
            if (director != null && kind.StartsWith("Cmd_", StringComparison.Ordinal))
            {
                var options = new List<string>(4);
                director.AppendRefitCommandCandidates(options, cid, kind, high, allowLowFallback: high,
                    excludeBattlefieldKeywords: false, requireNoCommanderAddress: false);
                if (options.Count > 0)
                    reply = options[NextShuffledIndex("squad_tac:" + cid + ":" + kind + ":" + high, options.Count)];
            }
            else if (director != null)
                reply = director.TryPickWingmanChimeWav(cid, kind);
            return reply ?? director?.TryPickWingmanChimeWav(cid, "QuickAck") ??
                owner.Audio.TryPickReadyVoiceBankClip(actor, "Roger");
        }

        private bool TryStartGenericCmdrSquadCall(in SquadSnapshot snap, string bucketKey, bool allHigh, bool abortOnCombat, bool urgent = false, string sceneLabel = "Interaction:SquadCall")
        {
            // `squad_generic.cmdr_calls` addresses plural teammates ("大家 / 你们这群精锐 / 各员按负责扇区"); never fire when < 2 companions are alive!
            if (!snap.LocalIsCommander || snap.TotalAliveFriendlyCompanionsMapWide < 2)
                return false;

            var sg = manifest?.squad_generic;
            if (sg?.cmdr_calls == null || !sg.cmdr_calls.TryGetValue(bucketKey, out var calls) || calls == null || calls.Length == 0)
                return false;

            bool hadSquadCasualty = snap.TotalAliveFriendlyCompanionsMapWide < snap.MaxFriendlyCompanionsSeenThisRaid;
            var readyCalls = calls.Where(w =>
                HasWavAudio(w) && (!IsAmbientScene(sceneLabel) || CanStartAmbient(w)) &&
                (!hadSquadCasualty || !w.EndsWith("cmdr_exfil_high_01.wav", StringComparison.OrdinalIgnoreCase))).ToArray();
            if (readyCalls.Length == 0) return false;

            int cIdx = NextShuffledIndex("squad_cmdr:" + bucketKey, readyCalls.Length);
            var seq = new List<ScheduledTurn>(2)
            {
                new ScheduledTurn { Actor = snap.Main, ExpectedCharId = DollAffinityStore.CommanderCharId, Wav = readyCalls[cIdx], Urgent = urgent }
            };

            // Pick AT MOST ONE nearby alive doll (<= 34m), rotating smoothly across squadmates and covering ALL 69 playable dolls!
            var nearbyDolls = new List<(string Cid, Player Actor, float Score)>(snap.DollMap.Count);
            foreach (var kv in snap.DollMap)
            {
                if (kv.Value == null) continue;
                float dSqr = (kv.Value.Position - snap.Main.Position).sqrMagnitude;
                if (dSqr > 34f * 34f) continue;
                // Slightly penalize the doll who replied last time so all squadmates share Commander interactions
                float score = dSqr + (string.Equals(kv.Key, lastGenericSquadResponderCid, StringComparison.Ordinal) ? 400f : 0f);
                nearbyDolls.Add((kv.Key, kv.Value, score));
            }
            nearbyDolls.Sort((a, b) => a.Score.CompareTo(b.Score));

            // A team composition is not a command. In particular, a status check cannot
            // be answered with an assault promise. Choose by the line that actually played.
            string replyKind = SquadCallReplyKind(readyCalls[cIdx]);
            foreach (var candidate in nearbyDolls)
            {
                string replyWav = PickSquadCallReply(candidate.Actor, candidate.Cid, replyKind, allHigh, snap.AliveDollIds);
                if (string.IsNullOrEmpty(replyWav)) continue;
                seq.Add(new ScheduledTurn { Actor = candidate.Actor, ExpectedCharId = candidate.Cid, Wav = replyWav });
                lastGenericSquadResponderCid = candidate.Cid;
                break;
            }

            // Require at least 2 turns when companions are present so Commander calls always feel genuinely interactive!
            if (snap.AliveDollIds.Count > 0 && seq.Count < 2)
                return false;

            return StartTurnSequence(seq, abortOnCombat, sceneLabel: sceneLabel);
        }

        private void AwardSquadAffinityXp(GameWorld world, Player main, int xp)
        {
            if (DollAffinityStore.Instance == null || xp <= 0) return;
            var snap = CaptureSquad(world, main, includeDowned: true);
            for (int i = 0; i < snap.AliveDollIds.Count; i++)
                DollAffinityStore.Instance.AddRaidXp(snap.AliveDollIds[i], xp);
        }

        private static VoiceFacts MagazineFacts(Player player, Weapon weapon)
        {
            // A nearly empty magazine proves nothing about remaining spares. Require
            // the actual inserted magazine and no other magazine in the loadout.
            var current = weapon.GetCurrentMagazine();
            var equipment = player?.Inventory?.Equipment;
            if (current == null || equipment == null) return VoiceFacts.None;
            bool found = false;
            foreach (var item in equipment.GetAllItems())
            {
                if (!Gfl2Cast.Is<Magazine>(item)) continue;
                if (!Gfl2Ref.Same(item, current)) return VoiceFacts.None;
                found = true;
            }
            return found ? VoiceFacts.LastMag : VoiceFacts.None;
        }
        private static void AfterCheckAmmo(Player.FirearmController __instance)
        {
            try
            {
                var self = Instance;
                if (self == null || !self.IsReady || self.IsSequencePlaying || __instance?.Item == null) return;
                var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = world?.MainPlayer;
                if (Gfl2Cast.Is<HideoutGameWorld>(world) || !Rendering.RaidWorldReady.IsBattleRaid || main == null || !Gfl2Ref.Same(main.HandsController, __instance)) return;

                var snap = self.CaptureSquad(world, main);
                if (!snap.LocalIsCommander) return;

                int magCount = __instance.Item.GetCurrentMagazineCount();
                if (magCount >= 1 && magCount <= 5)
                    self.TryPlayCmdrEaster(main, "LowMag_Check", 55f, MagazineFacts(main, __instance.Item));
            }
            catch { }
        }

        private static void AfterContainerInteract(LootableContainer __instance, InteractionResult interactionResult)
        {
            try
            {
                var self = Instance;
                if (self == null || !self.IsReady || self.IsSequencePlaying || __instance == null || interactionResult == null) return;
                if (interactionResult.InteractionType != EInteractionType.Open) return;
                var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
                var main = world?.MainPlayer;
                if (Gfl2Cast.Is<HideoutGameWorld>(world) || !Rendering.RaidWorldReady.IsBattleRaid || main == null || (main.Position - __instance.transform.position).sqrMagnitude > 4.5f * 4.5f) return;

                int cid = __instance.GetInstanceID();
                if (!self.inspectedContainerIds.Add(cid)) return;

                var rootItem = __instance.ItemOwner?.RootItem;
                if (rootItem == null) return;
                int childCount = rootItem.GetAllItems().Count() - 1;
                if (childCount <= 0)
                {
                    self.consecutiveEmptyContainers++;
                    if (self.consecutiveEmptyContainers >= 3)
                    {
                        self.consecutiveEmptyContainers = 0;
                        var snap = self.CaptureSquad(world, main);
                        if (snap.LocalIsCommander)
                            self.TryPlayCmdrEaster(main, "EmptyBox_3x", 120f);
                    }
                }
                else
                {
                    self.consecutiveEmptyContainers = 0;
                }
            }
            catch { }
        }

        internal sealed class AuditionTurnInfo
        {
            public string CharId;
            public string SpeakerName;
            public string Wav;
            // Optional archive-specific caption. Never changes the subtitle of the raid take.
            public string SubtitleOverride;
            public bool AudioReady;
        }

        internal sealed class AuditionSceneInfo
        {
            public string Category; // "daily" | "combat" | "loot" | "injury" | "rescue" | "solo" | "squad"
            public string Badge;
            public string Title;
            public AuditionTurnInfo[] Turns;
            public bool AudioReady;
        }

        private static readonly Dictionary<string, (string BroadCat, string Badge, string Title)> EasterKeyLabels =
            new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Clutch_Survival"] = ("injury", "绝境生还", "濒死幸存包扎感言"),
                ["EmptyBox_3x"]     = ("loot",   "连开空箱", "连续搜索空容器吐槽"),
                ["Exfil_Final5s"]   = ("loot",   "撤离读秒", "撤离最后五秒倒计时"),
                ["KillStreak_5"]    = ("combat", "五连歼敌", "连续击毙五名敌军"),
                ["LongHeadshot"]    = ("combat", "超远爆头", "百米外精准爆头击杀"),
                ["LowMag_Check"]    = ("combat", "弹匣告急", "检视弹匣余弹不足"),
                ["Loot_Gold"]       = ("loot",   "高价出金", "搜获高价值贵重情报物资"),
                ["Loot_Tech"]       = ("loot",   "精密电子", "搜获显卡与军工电子元件"),
                ["Loot_Med"]        = ("loot",   "高阶医疗", "搜获高阶急救手术器材"),
                ["Loot_Booze"]      = ("loot",   "搜获佳酿", "搜获私酿酒水与饮品"),
                ["Loot_Food"]       = ("loot",   "搜获零食", "搜获甜食咖啡与军粮"),
                ["Night_NVG"]       = ("daily",  "夜战开启", "开启夜视仪与夜间潜行"),
                ["Overweight"]      = ("injury", "重装超重", "负重超限行军感言"),
                ["Weather_RainFog"] = ("daily",  "暴雨浓雾", "恶劣天气行军感言"),
                ["Weather_Rain"]    = ("daily",  "雨天行军", "降雨天气环境感言"),
                ["Map_GroundZero"]  = ("daily",  "地图简报", "战区简报 · 中心区"),
                ["Map_Factory"]     = ("daily",  "地图简报", "战区简报 · 工厂"),
                ["Map_Customs"]     = ("daily",  "地图简报", "战区简报 · 海关"),
                ["Map_Woods"]       = ("daily",  "地图简报", "战区简报 · 森林"),
                ["Map_Shoreline"]   = ("daily",  "地图简报", "战区简报 · 海岸线"),
                ["Map_Interchange"] = ("daily",  "地图简报", "战区简报 · 立交桥"),
                ["Map_Reserve"]     = ("daily",  "地图简报", "战区简报 · 储备站"),
                ["Map_Lighthouse"]  = ("daily",  "地图简报", "战区简报 · 灯塔"),
                ["Map_Streets"]     = ("daily",  "地图简报", "战区简报 · 塔科夫街区"),
                ["Map_Labs"]        = ("daily",  "地图简报", "战区简报 · 实验室")
            };

        private static readonly Dictionary<string, string> CmdrSquadCallLabels =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["deploy_low"]  = "小队出击动员 · 标准",
                ["deploy_high"] = "小队出击动员 · 铭契",
                ["patrol_low"]  = "小队巡逻整队 · 标准",
                ["patrol_high"] = "小队巡逻关怀 · 铭契",
                ["combat_low"]  = "小队接敌号令 · 标准",
                ["combat_high"] = "小队接敌协同 · 铭契",
                ["exfil_low"]   = "小队撤离集结 · 标准",
                ["exfil_high"]  = "小队撤离归途 · 铭契"
            };

        private AuditionTurnInfo MakeAuditionTurn(string charId, string wav, string fallbackSpeaker = null)
        {
            string spk = VoiceSubtitleOverlay.LookupSpeakerName(charId, null);
            if (string.IsNullOrEmpty(spk))
            {
                var ch = owner?.Catalog?.Manifest?.characters?.FirstOrDefault(c => c != null && c.id == charId);
                spk = ch != null ? WardrobeAssignments.CleanEnemyDisplayName(ch.name) : (fallbackSpeaker ?? "战术终端");
            }
            return new AuditionTurnInfo
            {
                CharId = charId ?? "",
                SpeakerName = spk ?? "战术终端",
                Wav = wav ?? "",
                AudioReady = HasWavAudio(wav)
            };
        }

        private AuditionTurnInfo[] ConvertTurns(TurnSpec[] specs, string doll = null, string enemy = null, string enemyName = null)
        {
            if (specs == null || specs.Length == 0) return Array.Empty<AuditionTurnInfo>();
            var arr = new List<AuditionTurnInfo>(specs.Length);
            for (int i = 0; i < specs.Length; i++)
            {
                var t = specs[i];
                if (t == null || string.IsNullOrEmpty(t.wav)) continue;
                // Nemesis rows store a role only. Resolve it against this encounter, not the player.
                string cid = t.SpeakerId;
                if (string.IsNullOrEmpty(cid))
                    cid = t.role == "doll" ? doll : t.role == "enemy" ? enemy : null;
                var turn = MakeAuditionTurn(cid, t.wav, t.speaker);
                if (t.role == "enemy" && !string.IsNullOrEmpty(enemyName))
                    turn.SpeakerName = enemyName;
                arr.Add(turn);
            }
            return arr.ToArray();
        }

        private string FormatDollGroupNames(IEnumerable<string> charIds, AuditionTurnInfo[] fallbackTurns = null)
        {
            var names = new List<string>(4);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (charIds != null)
            {
                foreach (var cid in charIds)
                {
                    if (string.IsNullOrEmpty(cid) || !seen.Add(cid)) continue;
                    names.Add(VoiceSubtitleOverlay.LookupSpeakerName(cid, cid));
                }
            }
            if (names.Count == 0 && fallbackTurns != null)
            {
                for (int i = 0; i < fallbackTurns.Length; i++)
                {
                    string spk = fallbackTurns[i]?.SpeakerName;
                    if (!string.IsNullOrEmpty(spk) && seen.Add(spk))
                        names.Add(spk);
                }
            }
            return names.Count > 0 ? string.Join(" × ", names) : "战术小队";
        }

        private string ResolveBossDisplayName(string[] enemyCharIds, string skinId)
        {
            if (enemyCharIds != null && !string.IsNullOrEmpty(skinId))
            {
                foreach (var id in enemyCharIds)
                {
                    var unit = owner?.Catalog?.Manifest?.characters?.FirstOrDefault(ch => ch?.id == id);
                    var skin = unit?.skins?.FirstOrDefault(s => s?.id == skinId);
                    if (skin != null)
                        return WardrobeAssignments.CleanEnemyDisplayName(
                            id.StartsWith("gfl2.enemy.", StringComparison.Ordinal) ? skin.name : unit.name);
                }
            }
            if (enemyCharIds != null)
            {
                for (int i = 0; i < enemyCharIds.Length; i++)
                {
                    string cid = enemyCharIds[i];
                    if (string.IsNullOrEmpty(cid)) continue;
                    string spk = VoiceSubtitleOverlay.LookupSpeakerName(cid, null);
                    if (!string.IsNullOrEmpty(spk)) return spk;
                    var ch = owner?.Catalog?.Manifest?.characters?.FirstOrDefault(c => c != null && c.id == cid);
                    if (ch != null) return WardrobeAssignments.CleanEnemyDisplayName(ch.name);
                }
            }
            return "敌方首领";
        }

        private static void AppendScene(List<AuditionSceneInfo> list, string cat, string badge, string title, AuditionTurnInfo[] turns)
        {
            if (turns == null || turns.Length == 0) return;
            bool ready = true;
            for (int i = 0; i < turns.Length; i++)
            {
                if (turns[i] == null || !turns[i].AudioReady)
                {
                    ready = false;
                    break;
                }
            }
            list.Add(new AuditionSceneInfo
            {
                Category = cat,
                Badge = badge,
                Title = title,
                Turns = turns,
                AudioReady = ready
            });
        }

        internal List<AuditionSceneInfo> CollectAuditionScenes(string charId, WardrobeChoice enemyChoice = null)
        {
            var list = new List<AuditionSceneInfo>(96);
            if (string.IsNullOrEmpty(charId)) return list;

            bool isCmdr = string.Equals(charId, DollAffinityStore.CommanderCharId, StringComparison.Ordinal);
            bool isEnemy = enemyChoice != null || charId.StartsWith("gfl2.enemy.", StringComparison.Ordinal);

            void AddBranches(string cat, string badge, string baseTitle, BranchSpec[] branches)
            {
                if (branches == null) return;
                for (int i = 0; i < branches.Length; i++)
                {
                    var turns = ConvertTurns(branches[i]?.turns);
                    if (turns.Length == 0 || (isCmdr && !turns.Any(t => t.CharId == charId))) continue;
                    string suffix = branches.Length > 1 ? (" · 其" + (i + 1)) : "";
                    AppendScene(list, cat, badge, baseTitle + suffix, turns);
                }
            }

            // Index a dialogue under both participants while retaining its original turn order.
            void AddPartner(string partnerId)
            {
                string selfName = VoiceSubtitleOverlay.LookupSpeakerName(partnerId, "战术人形");
                if (manifest?.solo_duo != null && manifest.solo_duo.TryGetValue(partnerId, out var sd) && sd != null)
                {
                    string prefix = isCmdr ? selfName + " · " : "";
                    AddBranches("solo", "独处·标准", prefix + "双人出击部署（标准好感）", sd.deploy_low);
                    AddBranches("solo", "独处·标准", prefix + "双人巡逻闲聊（标准好感）", sd.patrol_low);
                    AddBranches("solo", "独处·铭契", prefix + "双人出击部署（铭契好感）", sd.deploy_high);
                    AddBranches("solo", "独处·铭契", prefix + "双人协力歼敌（铭契好感）", sd.coop_kill_high);
                    AddBranches("solo", "独处·铭契", prefix + "护主紧急反击（铭契好感）", sd.protect_cmdr_high);
                    AddBranches("solo", "独处·铭契", prefix + "双人静谧私语（铭契好感）", sd.patrol_high);
                    AddBranches("solo", "独处·铭契", prefix + "携手撤离归途（铭契好感）", sd.exfil_high);
                }
                if (rescueManifest != null)
                {
                    if (rescueManifest.cmdr_rescues_doll != null &&
                        rescueManifest.cmdr_rescues_doll.TryGetValue(partnerId, out var c2d) && c2d != null)
                    {
                        if (c2d.low?.turns != null)
                            AppendScene(list, "rescue", "获救·标准", "指挥官救起" + selfName + "（标准好感）", ConvertTurns(c2d.low.turns));
                        if (c2d.high?.turns != null)
                            AppendScene(list, "rescue", "获救·铭契", "指挥官救起" + selfName + "（铭契好感）", ConvertTurns(c2d.high.turns));
                    }

                    if (rescueManifest.doll_rescues_cmdr != null &&
                        rescueManifest.doll_rescues_cmdr.TryGetValue(partnerId, out var d2c) && d2c != null)
                    {
                        if (d2c.low?.turns != null)
                            AppendScene(list, "rescue", "救主·标准", selfName + "救起指挥官（标准好感）", ConvertTurns(d2c.low.turns));
                        if (d2c.high?.turns != null)
                            AppendScene(list, "rescue", "救主·铭契", selfName + "救起指挥官（铭契好感）", ConvertTurns(d2c.high.turns));
                    }
                }
            }
            if (isCmdr)
            {
                var partners = new SortedSet<string>(StringComparer.Ordinal);
                if (manifest?.solo_duo != null) partners.UnionWith(manifest.solo_duo.Keys);
                if (rescueManifest?.cmdr_rescues_doll != null) partners.UnionWith(rescueManifest.cmdr_rescues_doll.Keys);
                if (rescueManifest?.doll_rescues_cmdr != null) partners.UnionWith(rescueManifest.doll_rescues_cmdr.Keys);
                foreach (var partnerId in partners) AddPartner(partnerId);
            }
            else if (!isEnemy)
            {
                AddPartner(charId);
                string selfName = VoiceSubtitleOverlay.LookupSpeakerName(charId, "战术人形");
                if (rescueManifest != null)
                {
                    if (rescueManifest.generic_ally_rescue != null &&
                        rescueManifest.generic_ally_rescue.TryGetValue(charId, out var genRescue) && genRescue != null)
                    {
                        if (!string.IsNullOrEmpty(genRescue.rescue_ally_wav))
                            AppendScene(list, "rescue", "友军施救", "战地拉起倒地队友", new[] { MakeAuditionTurn(charId, genRescue.rescue_ally_wav, selfName) });
                        if (!string.IsNullOrEmpty(genRescue.rescued_by_ally_wav))
                            AppendScene(list, "rescue", "获救致谢", "被队友拉起后致谢", new[] { MakeAuditionTurn(charId, genRescue.rescued_by_ally_wav, selfName) });
                    }

                    if (rescueManifest.doll_easter_rescues != null)
                    {
                        for (int i = 0; i < rescueManifest.doll_easter_rescues.Length; i++)
                        {
                            var er = rescueManifest.doll_easter_rescues[i];
                            if (er?.turns == null || (er.rescuer != charId && er.rescued != charId))
                                continue;
                            var turns = ConvertTurns(er.turns);
                            if (turns.Length == 0) continue;
                            bool isRescuer = er.rescuer == charId;
                            string partnerCid = isRescuer ? er.rescued : er.rescuer;
                            string partnerName = VoiceSubtitleOverlay.LookupSpeakerName(partnerCid, "队友");
                            string badge = isRescuer ? "互救彩蛋·施救" : "互救彩蛋·获救";
                            string title = isRescuer
                                ? ("战地互救 · 救起" + partnerName)
                                : ("战地互救 · 由" + partnerName + "救起");
                            AppendScene(list, "rescue", badge, title, turns);
                        }
                    }
                }

                var deHeal = manifest?.doll_easter_eggs;
                if (deHeal != null)
                {
                    if (deHeal.mutual_heal_healers != null && deHeal.mutual_heal_healers.TryGetValue(charId, out var healWav) && !string.IsNullOrEmpty(healWav))
                        AppendScene(list, "rescue", "战地包扎", "为受伤队友紧急包扎", new[] { MakeAuditionTurn(charId, healWav, selfName) });
                    if (deHeal.mutual_heal_thanks != null && deHeal.mutual_heal_thanks.TryGetValue(charId, out var thkWav) && !string.IsNullOrEmpty(thkWav))
                        AppendScene(list, "rescue", "包扎致谢", "接受队友医疗包扎致谢", new[] { MakeAuditionTurn(charId, thkWav, selfName) });
                }
            }

            if (!isEnemy) AppendRefitArchive(list, charId);
            if (manifest == null) return list;

            // 3. Canonical Commander Squads
            if (manifest.canonical_cmdr_squads != null)
            {
                foreach (var sq in manifest.canonical_cmdr_squads)
                {
                    if (sq?.turns == null) continue;
                    bool match = isCmdr || (sq.required_dolls != null && sq.required_dolls.Contains(charId)) || sq.turns.Any(t => t?.SpeakerId == charId);
                    if (!match) continue;
                    var turns = ConvertTurns(sq.turns);
                    if (turns.Length > 0)
                    {
                        string members = FormatDollGroupNames(sq.required_dolls, turns);
                        AppendScene(list, "squad", "经典小队", "小队集结 · " + members, turns);
                    }
                }
            }

            // Only participants with a spoken turn are included here.
            if (!isEnemy && manifest.golden_combos != null)
            {
                foreach (var cb in manifest.golden_combos)
                {
                    if (cb == null) continue;
                    if (cb.low_branches != null)
                    {
                        for (int i = 0; i < cb.low_branches.Length; i++)
                        {
                            var br = cb.low_branches[i];
                            if (br?.turns == null || !br.turns.Any(t => t?.SpeakerId == charId)) continue;
                            var turns = ConvertTurns(br.turns);
                            string members = FormatDollGroupNames(br.required_dolls, turns);
                            AppendScene(list, "squad", "协同组合·标准", members + (cb.low_branches.Length > 1 ? (" · 其" + (i + 1)) : ""), turns);
                        }
                    }
                    if (cb.high_branches != null)
                    {
                        for (int i = 0; i < cb.high_branches.Length; i++)
                        {
                            var br = cb.high_branches[i];
                            if (br?.turns == null || !br.turns.Any(t => t?.SpeakerId == charId)) continue;
                            var turns = ConvertTurns(br.turns);
                            string members = FormatDollGroupNames(br.required_dolls, turns);
                            AppendScene(list, "squad", "协同组合·铭契", members + (cb.high_branches.Length > 1 ? (" · 其" + (i + 1)) : ""), turns);
                        }
                    }
                }
            }

            // 5. Pure Doll Faction Squads (both low & high branches)
            if (!isCmdr && !isEnemy && manifest.pure_doll_squads != null)
            {
                foreach (var ps in manifest.pure_doll_squads)
                {
                    if (ps == null) continue;
                    if (ps.low_branches != null)
                    {
                        for (int i = 0; i < ps.low_branches.Length; i++)
                        {
                            var br = ps.low_branches[i];
                            if (br?.turns == null || !br.turns.Any(t => t?.SpeakerId == charId)) continue;
                            var turns = ConvertTurns(br.turns);
                            string members = FormatDollGroupNames(br.required_dolls, turns);
                            AppendScene(list, "squad", "同阵营小队", members + " · 标准协同", turns);
                        }
                    }
                    if (ps.high_branches != null)
                    {
                        for (int i = 0; i < ps.high_branches.Length; i++)
                        {
                            var br = ps.high_branches[i];
                            if (br?.turns == null || !br.turns.Any(t => t?.SpeakerId == charId)) continue;
                            var turns = ConvertTurns(br.turns);
                            string members = FormatDollGroupNames(br.required_dolls, turns);
                            AppendScene(list, "squad", "同阵营小队·铭契", members + " · 默契协同", turns);
                        }
                    }
                }
            }

            // 6. Multi-branch Doll Banter Pairs (D01..D50)
            if (!isCmdr && !isEnemy && manifest.doll_banter_pairs != null)
            {
                foreach (var bp in manifest.doll_banter_pairs)
                {
                    if (bp?.branches == null) continue;
                    bool involved = (bp.dolls != null && bp.dolls.Contains(charId)) ||
                                    bp.branches.Any(b => b?.turns != null && b.turns.Any(t => t?.SpeakerId == charId));
                    if (!involved) continue;
                    string partnerNames = FormatDollGroupNames(bp.dolls);
                    for (int i = 0; i < bp.branches.Length; i++)
                    {
                        var turns = ConvertTurns(bp.branches[i]?.turns);
                        if (turns.Length > 0)
                            AppendScene(list, "squad", "同伴闲聊", partnerNames + (bp.branches.Length > 1 ? (" · 对话" + (i + 1)) : ""), turns);
                    }
                }
            }

            // 7. Squad Generic Calls (Commander universal) & Squad Replies (Playable Dolls)
            if (manifest.squad_generic != null)
            {
                if (isCmdr && manifest.squad_generic.cmdr_calls != null)
                {
                    foreach (var kv in manifest.squad_generic.cmdr_calls)
                    {
                        if (kv.Value == null) continue;
                        string callZh = CmdrSquadCallLabels.TryGetValue(kv.Key, out var cz) ? cz : "小队战术号令";
                        for (int i = 0; i < kv.Value.Length; i++)
                        {
                            string suffix = kv.Value.Length > 1 ? (" · 其" + (i + 1)) : "";
                            AppendScene(list, "squad", "通用小队号令", callZh + suffix,
                                new[] { MakeAuditionTurn(charId, kv.Value[i], "指挥官") });
                        }
                    }
                }
                else if (!isEnemy)
                {
                    if (manifest.squad_generic.doll_replies_low != null && manifest.squad_generic.doll_replies_low.TryGetValue(charId, out var rLow) && rLow != null)
                    {
                        for (int i = 0; i < rLow.Length; i++)
                            AppendScene(list, "squad", "小队应答·标准", "响应指挥官号令（标准好感）" + (rLow.Length > 1 ? (" · 其" + (i + 1)) : ""),
                                new[] { MakeAuditionTurn(charId, rLow[i]) });
                    }
                    if (manifest.squad_generic.doll_replies_high != null && manifest.squad_generic.doll_replies_high.TryGetValue(charId, out var rHigh) && rHigh != null)
                    {
                        for (int i = 0; i < rHigh.Length; i++)
                            AppendScene(list, "squad", "小队应答·铭契", "响应指挥官号令（铭契好感）" + (rHigh.Length > 1 ? (" · 其" + (i + 1)) : ""),
                                new[] { MakeAuditionTurn(charId, rHigh[i]) });
                    }
                }
            }

            // 8. Situational Easter Eggs (Map Briefings, Loot, Weather, Clutch Survival, Kill Streak)
            if (isCmdr && manifest.cmdr_easter_eggs != null)
            {
                foreach (var kv in manifest.cmdr_easter_eggs)
                {
                    if (kv.Value == null) continue;
                    var meta = EasterKeyLabels.TryGetValue(kv.Key, out var em) ? em : ("daily", "战局彩蛋", "特殊战况感言");
                    for (int i = 0; i < kv.Value.Length; i++)
                    {
                        string suffix = kv.Value.Length > 1 ? (" · 其" + (i + 1)) : "";
                        AppendScene(list, meta.Item1, meta.Item2, meta.Item3 + suffix,
                            new[] { MakeAuditionTurn(charId, kv.Value[i], "指挥官") });
                    }
                }
            }

            if (!isCmdr && !isEnemy && manifest.doll_easter_eggs != null)
            {
                var de = manifest.doll_easter_eggs;
                if (de.solo_by_category != null)
                {
                    foreach (var catKv in de.solo_by_category)
                    {
                        if (catKv.Value != null && catKv.Value.TryGetValue(charId, out var wavs) && wavs != null)
                        {
                            var meta = EasterKeyLabels.TryGetValue(catKv.Key, out var em) ? em : ("loot", "战局彩蛋", "特殊战况触发");
                            for (int i = 0; i < wavs.Length; i++)
                            {
                                string suffix = wavs.Length > 1 ? (" · 其" + (i + 1)) : "";
                                AppendScene(list, meta.Item1, meta.Item2, meta.Item3 + suffix,
                                    new[] { MakeAuditionTurn(charId, wavs[i]) });
                            }
                        }
                    }
                }
                if (de.duo_loot_gold != null)
                {
                    foreach (var dg in de.duo_loot_gold)
                    {
                        if (dg == null || (dg.finder != charId && dg.partner != charId)) continue;
                        var turns = ConvertTurns(dg.turns);
                        if (turns.Length > 0)
                        {
                            string pairTitle = FormatDollGroupNames(new[] { dg.finder, dg.partner }, turns);
                            AppendScene(list, "loot", "双人出金", "搜获高价物资互动 · " + pairTitle, turns);
                        }
                    }
                }
            }

            // 9. Commander x Boss & Doll x Nemesis Encounters (Zero raw CB01/B01 English IDs!)
            bool EncounterInArchive(string[] ids, string skin)
            {
                if (!isEnemy || ids == null) return false;
                if (enemyChoice == null) return ids.Contains(charId);
                // A single character may carry several enemy packs (leader / heavy / scout).
                // When a voice alias is specified, never use its siblings' encounters.
                if (!string.IsNullOrEmpty(skin) && !string.Equals(enemyChoice.Skin?.id, skin, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (ids.Contains(charId)) return true;
                return ids.Contains(enemyChoice.Character.id) &&
                       !ids.Any(x => x != enemyChoice.Character.id && x.StartsWith("gfl2.enemy.", StringComparison.Ordinal)
                                    && owner.Audio.GetVoicePhrases(x) != null);
            }
            if (manifest.cmdr_boss_encounters != null)
            {
                foreach (var cb in manifest.cmdr_boss_encounters)
                {
                    if (cb == null) continue;
                    bool match = isCmdr || EncounterInArchive(cb.enemy_char_ids, cb.enemy_skin_id);
                    if (!match) continue;
                    string bossName = ResolveBossDisplayName(cb.enemy_char_ids, cb.enemy_skin_id);
                    if (isCmdr && !string.IsNullOrEmpty(cb.spot_wav))
                        AppendScene(list, "squad", "首领目击", "遭遇强敌预警 · " + bossName,
                            new[] { MakeAuditionTurn(DollAffinityStore.CommanderCharId, cb.spot_wav, "指挥官") });
                    var clash = ConvertTurns(cb.clash_turns);
                    if (clash.Length > 0)
                        AppendScene(list, "squad", "首领交锋", "宿命交锋对话 · 指挥官 × " + bossName, clash);
                    if (isCmdr && !string.IsNullOrEmpty(cb.kill_wav))
                        AppendScene(list, "squad", "首领击破", "强敌讨伐确认 · " + bossName,
                            new[] { MakeAuditionTurn(DollAffinityStore.CommanderCharId, cb.kill_wav, "指挥官") });
                }
            }

            if (manifest.doll_boss_nemesis != null)
            {
                foreach (var dn in manifest.doll_boss_nemesis)
                {
                    if (dn == null) continue;
                    bool match = (!isEnemy && dn.doll_char_id == charId) ||
                                 EncounterInArchive(dn.enemy_char_ids, dn.enemy_skin_id);
                    if (!match) continue;
                    string dollName = VoiceSubtitleOverlay.LookupSpeakerName(dn.doll_char_id, "战术人形");
                    string bossName = ResolveBossDisplayName(dn.enemy_char_ids, dn.enemy_skin_id);
                    string rival = isEnemy ? charId : dn.enemy_char_ids?.FirstOrDefault(
                        s => !string.IsNullOrEmpty(s) && s.StartsWith("gfl2.enemy.", StringComparison.Ordinal));
                    var clash = ConvertTurns(dn.engage_turns, dn.doll_char_id, rival, bossName);
                    if (clash.Length > 0)
                        AppendScene(list, "squad", "宿敌对决", "交火对决 · " + dollName + " × " + bossName, clash);
                    if (!isEnemy && dn.doll_char_id == charId && !string.IsNullOrEmpty(dn.kill_wav))
                        AppendScene(list, "squad", "宿敌击破", "终结强敌 · 击败" + bossName,
                            new[] { MakeAuditionTurn(dn.doll_char_id, dn.kill_wav, dollName) });
                }
            }

            return list;
        }

        private static readonly (string Stage, string Label)[] RefitArchiveLabels =
        {
            ("standby", "入席"), ("neutral", "出击准备"), ("deploy", "出击确认"),
            ("deploy_high", "出击确认·铭契"), ("gift", "收礼"), ("gift_high", "收礼·铭契"),
            ("levelup", "好感提升"), ("vow", "誓约")
        };

        // This is a read-only projection of the reviewed menu manifest. Browsing it must
        // never consume a shuffle ticket, change a cooldown or start a raid interaction.
        private void AppendRefitArchive(List<AuditionSceneInfo> list, string charId)
        {
            if (refit == null) return;
            if (refit.singles.TryGetValue(charId, out var stages) && stages != null)
            {
                var labels = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                var order = new List<string>();
                foreach (var stage in RefitArchiveLabels)
                {
                    if (!stages.TryGetValue(stage.Stage, out var files) || files == null) continue;
                    int n = 0;
                    foreach (var wav in files)
                    {
                        if (string.IsNullOrEmpty(wav)) continue;
                        if (!labels.TryGetValue(wav, out var uses))
                        {
                            labels.Add(wav, uses = new List<string>());
                            order.Add(wav);
                        }
                        uses.Add(stage.Label + (files.Length > 1 ? " " + (++n) : ""));
                    }
                }
                foreach (var wav in order)
                {
                    var line = MakeAuditionTurn(charId, wav);
                    line.SubtitleOverride = RefitSubtitle(wav);
                    AppendScene(list, "refit", "整备", string.Join(" / ", labels[wav]), new[] { line });
                }
            }
            if (refit.scenes == null) return;
            foreach (var scene in refit.scenes)
            {
                if (scene?.turns == null || !scene.turns.Any(t => t?.SpeakerId == charId)) continue;
                var turns = ConvertTurns(scene.turns);
                foreach (var t in turns) t.SubtitleOverride = RefitSubtitle(t.Wav);
                string members = FormatDollGroupNames(turns.Select(t => t.CharId), turns);
                AppendScene(list, "refit", "出击彩蛋", members + (scene.high_only ? " · 铭契" : ""), turns);
            }
        }
        // Menu auto-play has its own reviewed list. Raid dialogues and the complete audition
        // catalogue stay in the V2/tactical manifests, even for the same set of actors.
        #pragma warning disable 0649
        private sealed class RefitManifest
        {
            public int version;
            public Dictionary<string, Dictionary<string, string[]>> singles;
            public RefitScene[] scenes;
            public Dictionary<string, string> subtitles;
        }

        private sealed class RefitScene
        {
            public string id;
            public bool needs_commander;
            public bool high_only;
            public TurnSpec[] turns;
        }
        #pragma warning restore 0649

        private RefitManifest refit;

        private void LoadRefitManifest(string path)
        {
            try
            {
                var data = JsonConvert.DeserializeObject<RefitManifest>(File.ReadAllText(path));
                if (data?.version != 1 || data.singles == null || data.scenes == null)
                    throw new InvalidDataException("Expected version 1 with singles and scenes");
                refit = data;
            }
            catch (Exception e)
            {
                // Fail closed for automatic lines only. Never fall back to combat on a partial install.
                Rendering.Plugin.Log?.LogWarning("Refit voice list unavailable: " + e.Message);
            }
        }

        // New local readings and context-specific captions never replace raid/archive text.
        internal string RefitSubtitle(string wav)
        {
            if (wav != null && refit?.subtitles != null && refit.subtitles.TryGetValue(wav, out string line))
                return line;
            return VoiceSubtitleOverlay.LookupSubtitleLine(wav);
        }

        private bool CanPlayRefitLine(string wav, bool includeCommander)
        {
            if (!HasWavAudio(wav)) return false;
            string text = RefitSubtitle(wav);
            return !string.IsNullOrWhiteSpace(text) && (includeCommander ||
                (!JapaneseCommanderAddresses.Contains(wav) && !VoiceSubtitleOverlay.ContainsCommanderAddressText(text)));
        }

        internal bool TryPickRefitDollWhisper(string dollCharId, string stage, bool highAffinity, bool commanderMode, out string wav)
        {
            wav = null;
            if (refit == null || string.IsNullOrEmpty(dollCharId) || string.IsNullOrEmpty(stage) ||
                !refit.singles.TryGetValue(dollCharId, out var pools) || pools == null)
                return false;

            // An inactive slot gets an acknowledgement, never a promise to deploy.
            // Only the player's selected male Commander can be addressed as such on this page.
            if (stage == "deploy" && !commanderMode) stage = "neutral";
            if (stage == "vow" && !highAffinity) return false;

            string Pick(string key)
            {
                if (!pools.TryGetValue(key, out var takes) || takes == null) return null;
                var ready = takes.Where(w => CanPlayRefitLine(w, commanderMode)).ToArray();
                if (ready.Length == 0) return null;
                int n = NextShuffledIndex("refit:" + dollCharId + ":" + key, ready.Length);
                return ready[n];
            }

            if (highAffinity && commanderMode) wav = Pick(stage + "_high");
            wav = wav ?? Pick(stage);
            if (wav == null && (stage == "deploy" || stage == "neutral")) wav = Pick("standby");
            if (wav == null && stage == "levelup") wav = Pick("gift");
            return wav != null;
        }

        internal bool TryPickRefitSquadSynergy(
            IReadOnlyCollection<string> activeCharIds,
            bool includeCommander,
            string newlyActivatedCharId,
            Func<string, bool> isSynergyOffCooldown,
            out string synergyKey,
            out string synergyTitle,
            out AuditionTurnInfo[] turns)
        {
            synergyKey = null;
            synergyTitle = null;
            turns = null;
            if (refit == null || activeCharIds == null || activeCharIds.Count < 2 ||
                !DollAffinityStore.IsPlayableDollId(newlyActivatedCharId)) return false;

            var active = new HashSet<string>(activeCharIds, StringComparer.Ordinal);
            if (active.Count < 2 || !active.Contains(newlyActivatedCharId)) return false;
            bool allHigh = DollAffinityStore.Instance != null &&
                           DollAffinityStore.Instance.EvaluateSquadConsistency(active.ToList()) == SquadAffinityState.AllHigh;

            // Validate the whole exchange, never remove one turn from a conversation.
            // The speakers themselves define the required party. The Commander can be
            // addressed, but must never join an automatic exchange between dolls.
            var choices = new List<RefitScene>();
            int bestRank = 0;
            foreach (var scene in refit.scenes)
            {
                if (scene?.turns == null || scene.turns.Length < 2 || string.IsNullOrEmpty(scene.id) ||
                    (scene.needs_commander && !includeCommander) || (scene.high_only && !allHigh))
                    continue;
                if (!scene.turns.Any(t => t?.SpeakerId == newlyActivatedCharId)) continue;
                if (scene.turns.Any(t => t == null || !DollAffinityStore.IsPlayableDollId(t.SpeakerId) ||
                    !active.Contains(t.SpeakerId) || (!string.IsNullOrEmpty(t.speaker) && t.speaker != t.SpeakerId))) continue;
                int count = scene.turns.Select(t => t.SpeakerId).Distinct().Count();
                int rank = count * 2 + (scene.high_only ? 1 : 0);
                if (count < 2 || rank < bestRank ||
                    (isSynergyOffCooldown != null && !isSynergyOffCooldown(scene.id)) ||
                    !scene.turns.All(t => CanPlayRefitLine(t.wav, includeCommander))) continue;

                if (rank > bestRank)
                {
                    choices.Clear();
                    bestRank = rank;
                }
                choices.Add(scene);
            }

            if (choices.Count == 0) return false;
            var chosen = choices[UnityEngine.Random.Range(0, choices.Count)];
            synergyKey = chosen.id;
            turns = ConvertTurns(chosen.turns);
            synergyTitle = FormatDollGroupNames(turns.Select(t => t.CharId), turns);
            return true;
        }

        public void Dispose()
        {
            hooks.UnpatchSelf();
            activeQueue.Clear();
            TacticalDirector?.Dispose();
            TacticalDirector = null;
            if (Gfl2Ref.Same(Instance, this))
                Instance = null;
        }
        #endregion
    }
}
