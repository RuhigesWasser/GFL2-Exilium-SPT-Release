using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Step-0 Pure-Code Squad Interactive Voice Director (`SquadInteractiveDirector`):
    ///   1. Commander Tactical Command Relay (`Alt+1..6` + all 30+ EFT Y-menu/F1 phrases):
    ///      - Commander speaks the order first (for Male Commander on `Alt+1..6` hotkeys, or natively on EFT `Say`),
    ///        then waits `clipDur + 0.22s` before dispatching 1 Primary Doll Reply (strict zero-overlap serialization).
    ///      - High-intensity orders (`PushAssault`, `EmergencyRegroup`, `CoverMe`, `NeedHelp`, `CalloutSniper`)
    ///        always append 1 crisp Secondary Wingman chime-in (`+0.22s` after Primary) when >=2 idle dolls are nearby.
    ///      - Routine orders occasionally (`25%`, 14s wingman CD) append 1 Secondary Wingman short chime-in.
    ///      - Rapid order switching (`<= 0.80s`) debounces & cancels stale queued replies; same-order spam (`<= 3.0s`)
    ///        downgrades to a crisp `QuickAck`.
    ///   2. Solo-to-Interactive Auto-Upgrade (`<= 32m` living squadmate present):
    ///      - Upgrades all 24 `cmdr_easter_eggs` (10 map briefings, loot, empty boxes, weather, NVG, overweight,
    ///        low mag, clutch survival, kill highlights, final-5s exfil) into 2-turn Commander -> Doll exchanges.
    ///      - Attaches contextual Doll companion reactions to Commander combat actions (reload, jam/empty, trauma,
    ///        heal, broken armor, grenade throw, threat spot, status fatigue, melee switch).
    ///   3. Bidirectional Living-Companion Touches:
    ///      - Reverse Commander -> Doll replies (`Ack_DollReload`, `Ack_DollHealOrHurt`, `Apology_FriendlyFire`, etc.).
    ///      - `[F]` Doll Backpack open/close lines (`Bag_Open` / `Bag_Close`).
    ///      - Calm stationary inventory/map lookout watch (`Idle_LookoutWatch`).
    ///      - Full 2-turn Friendly-Fire apology loop & multi-doll `Protect_Commander` reaction.
    ///   4. Multi-Take Shuffled Pools (`string[]` >= 2 takes per slot, `low` / `high` affinity tiers) backed by
    ///      `Audio/interactions-tactical.json`, with clean semantic fallback to existing voice banks before TTS lands.
    /// </summary>
    internal sealed class SquadInteractiveDirector : IDisposable
    {
        #region JSON Manifest Models (`Audio/interactions-tactical.json`)
        #pragma warning disable 0649
        [Serializable]
        internal sealed class DualTierPool
        {
            public string[] low;
            public string[] high;
        }

        [Serializable]
        internal sealed class TacticalInteractionManifest
        {
            public int version = 1;
            public string commander_id = DollAffinityStore.CommanderCharId;
            public Dictionary<string, string[]> cmdr_command_calls;
            public Dictionary<string, string[]> cmdr_reverse_replies;
            public Dictionary<string, Dictionary<string, DualTierPool>> doll_command_replies;
            public Dictionary<string, Dictionary<string, string[]>> doll_wingman_chimes;
            public Dictionary<string, Dictionary<string, DualTierPool>> doll_companion_reactions;
            public Dictionary<string, Dictionary<string, string[]>> doll_map_briefing_replies;
        }
        #pragma warning restore 0649
        #endregion

        private sealed class ShuffledDeck
        {
            public int[] Order;
            public int Cursor;
        }

        private sealed class QueuedRelay
        {
            public int Generation;
            public bool IsCommandReply;
            public bool CancelOnCombat;
            public bool Urgent;
            public float FireAt;
            public Player Actor;
            public string ExpectedCharId;
            public string ExactWav;
            public EPhraseTrigger FallbackTrigger;
            public string SceneLabel;
            public QueuedRelay FollowUpWingman;
        }

        internal static SquadInteractiveDirector Instance { get; private set; }

        private readonly DestroyerAppearance owner;
        private TacticalInteractionManifest manifest;

        // Shuffled non-repeating take decks & per-slot cooldowns
        private readonly Dictionary<string, ShuffledDeck> decks = new Dictionary<string, ShuffledDeck>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>(StringComparer.Ordinal);

        // Serialized relay scheduler
        private readonly List<QueuedRelay> pendingRelays = new List<QueuedRelay>(6);
        private int commandGeneration;
        private float lastCommandIssuedAt = -999f;
        private string lastCommandKey = "";
        private float lastWingmanChimeAt = -999f;
        private string lastPrimaryResponderCid = "";
        private string lastWingmanResponderCid = "";

        private QueuedRelay lastSpokenReply;
        private float lastSpokenReplyAt = -999f;
        private EPhraseTrigger awaitingCommandPhrase = EPhraseTrigger.None;
        // Active pending command awaiting exact Commander speech duration from CharacterAudio.MapVoice
        private int awaitingCmdrClipGen = -1;
        private float awaitingCmdrClipSince = -999f;

        // Stationary lookout watch state
        private Vector3 lastMovedAnchor;
        private float stationarySince = -1f;
        private int idleWatchCountThisRaid;

        // Combat activity timestamp
        private float lastCombatAt = -999f;

        internal bool HasDedicatedManifest => manifest != null;
        internal bool HasPendingRelays => pendingRelays.Count > 0;

        internal SquadInteractiveDirector(DestroyerAppearance plugin, string pluginDirectory)
        {
            owner = plugin;
            Instance = this;
            LoadManifest(Path.Combine(pluginDirectory, "Audio", "interactions-tactical.json"));
        }

        private void LoadManifest(string path)
        {
            if (!File.Exists(path))
            {
                Rendering.Plugin.Log?.LogInfo("[GFL2-TacticalVoice] Optional interactions-tactical.json not present yet; running with built-in voice-bank relay fallback.");
                return;
            }
            try
            {
                manifest = JsonConvert.DeserializeObject<TacticalInteractionManifest>(File.ReadAllText(path));
                int cmdrCalls = manifest?.cmdr_command_calls?.Count ?? 0;
                int dollCmds = manifest?.doll_command_replies?.Count ?? 0;
                int dollComp = manifest?.doll_companion_reactions?.Count ?? 0;
                Rendering.Plugin.Log?.LogInfo("[GFL2-TacticalVoice] Loaded interactions-tactical.json (v" +
                    (manifest?.version ?? 1) + ", cmdrCalls=" + cmdrCalls + ", dollCmdReplies=" + dollCmds + ", dollCompanion=" + dollComp + ").");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("[GFL2-TacticalVoice] Failed to parse interactions-tactical.json: " + e.Message);
            }
        }

        internal void ResetRaidState()
        {
            pendingRelays.Clear();
            cooldowns.Clear();
            commandGeneration = 0;
            lastCommandIssuedAt = -999f;
            lastCommandKey = "";
            lastWingmanChimeAt = -999f;
            lastPrimaryResponderCid = "";
            lastWingmanResponderCid = "";
            lastSpokenReply = null;
            lastSpokenReplyAt = -999f;
            awaitingCommandPhrase = EPhraseTrigger.None;
            awaitingCmdrClipGen = -1;
            awaitingCmdrClipSince = -999f;
            lastMovedAnchor = Vector3.zero;
            stationarySince = -1f;
            idleWatchCountThisRaid = 0;
            lastCombatAt = -999f;
        }

        internal void NotifyCombatActivity()
        {
            lastCombatAt = Time.unscaledTime;
            for (int i = pendingRelays.Count - 1; i >= 0; i--)
            {
                if (pendingRelays[i].CancelOnCombat)
                    pendingRelays.RemoveAt(i);
            }
        }

        /// <summary>
        /// Immediately cancels pre-kill enemy-callout / threat-spot / reload companion relays as soon as an enemy is killed,
        /// preventing the 6-line post-kill queue pileup ("Commander spots -> 2 dolls reply -> Commander kills -> 2 dolls reply")!
        /// </summary>
        internal void NotifyEnemyKilledSupersede()
        {
            for (int i = pendingRelays.Count - 1; i >= 0; i--)
            {
                var r = pendingRelays[i];
                string lbl = r.SceneLabel ?? "";
                bool isStalePreKillRelay =
                    lbl.IndexOf("CalloutEnemy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lbl.IndexOf("CalloutSniper", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lbl.IndexOf("SpotThreat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lbl.IndexOf("Cmdr_Reload", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lbl.IndexOf("Cmdr_LowMag", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lbl.IndexOf("Cmdr_GrenadeThrow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (!r.IsCommandReply && !r.Urgent);
                if (isStalePreKillRelay)
                    pendingRelays.RemoveAt(i);
            }
        }

        public void Dispose()
        {
            pendingRelays.Clear();
            cooldowns.Clear();
            if (Gfl2Ref.Same(Instance, this))
                Instance = null;
        }

        #region Tick & Serialized Relay Pump
        internal void Tick(GameWorld world, Player main, bool isRaidSettled)
        {
            if (world == null || main == null || owner?.Audio == null) return;
            if (!isRaidSettled) return;

            float now = Time.unscaledTime;

            // 1. Pump serialized relay queue (strictly one line at a time, never overlapping active Rescue/V2 scenes)
            if (pendingRelays.Count > 0)
            {
                bool v2Playing = Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying;
                for (int i = 0; i < pendingRelays.Count; i++)
                {
                    var r = pendingRelays[i];
                    if (now < r.FireAt) continue;

                    // Drop stale command replies superseded by a newer order
                    if (r.IsCommandReply && (r.Generation != commandGeneration || r.Generation == awaitingCmdrClipGen))
                    {
                        pendingRelays.RemoveAt(i);
                        i--;
                        continue;
                    }

                    // Never talk over active V2 / Rescue scenes
                    if (v2Playing)
                    {
                        if (r.IsCommandReply && now - r.FireAt > 3.5f)
                        {
                            pendingRelays.RemoveAt(i);
                            i--;
                        }
                        continue;
                    }

                    // Wait briefly if Commander or target speaker is still finishing their syllable
                    if (!CanRelay(r.Actor) || (r.IsCommandReply && !CanRelay(main)))
                    {
                        pendingRelays.RemoveAt(i);
                        i--;
                        continue;
                    }

                    if (!r.Urgent && owner.Audio.TryGetLocalSpeechRemaining(out float localRem) && localRem > 0.08f && !Gfl2Ref.Same(r.Actor, main))
                    {
                        r.FireAt = now + Mathf.Min(localRem + 0.18f, 2.2f);
                        continue;
                    }

                    pendingRelays.RemoveAt(i);
                    float playedDur = ExecuteRelay(r);
                    if (playedDur > 0.05f && r.IsCommandReply && !string.IsNullOrEmpty(r.ExactWav) &&
                        r.SceneLabel != null && r.SceneLabel.StartsWith("Tactical:Reply:", StringComparison.Ordinal))
                    {
                        lastSpokenReply = r;
                        lastSpokenReplyAt = now;
                    }
                    if (playedDur > 0.05f && r.FollowUpWingman != null)
                    {
                        // Schedule secondary wingman chime-in strictly AFTER primary reply ends + 0.22s!
                        var wing = r.FollowUpWingman;
                        wing.FireAt = now + Mathf.Clamp(playedDur, 0.45f, 6.5f) + 0.22f;
                        pendingRelays.Add(wing);
                        lastWingmanChimeAt = now;
                    }
                    break;
                }
            }

            // 2. Stationary Lookout Watch (`Idle_LookoutWatch` when Commander stands sorting bag/map >= 16s out of combat)
            TickStationaryLookoutWatch(world, main, now);
        }

        private static bool CanRelay(Player actor)
        {
            if (actor?.HealthController == null || !actor.HealthController.IsAlive || CharacterAudio.IsPlayerDowned(actor))
                return false;
            return !EchelonRuntime.TryGetMember(actor.ProfileId, out var state) ||
                   (state != null && state.IsAlive && !state.IsDowned && !state.HoldFire);
        }

        internal void CancelSpokenReplies()
        {
            commandGeneration++;
            awaitingCmdrClipGen = -1;
            lastSpokenReply = null;
            CancelPendingCommandReplies();
        }
        private float ExecuteRelay(QueuedRelay r)
        {
            if (!CanRelay(r?.Actor) || owner?.Audio == null) return 0f;
            var curChoice = owner.AudioChoice(r.Actor);
            if (curChoice?.Character == null) return 0f;
            if (!string.IsNullOrEmpty(r.ExpectedCharId) &&
                !string.Equals(curChoice.Character.id, r.ExpectedCharId, StringComparison.Ordinal))
                return 0f;

            FacialExpressionEngine.NotifyCompanionScene(r.Actor, r.SceneLabel, curChoice.Character.id);

            if (!string.IsNullOrEmpty(r.ExactWav) && owner.Audio.HasAudioFile(r.ExactWav))
            {
                if (owner.Audio.PlayExactRelativeClip(r.Actor, r.ExactWav, r.Urgent, out float dur, r.SceneLabel))
                    return dur;
            }

            if (r.FallbackTrigger != EPhraseTrigger.None && r.FallbackTrigger != EPhraseTrigger.PhraseNone)
            {
                bool prevExplicit = CharacterAudio.ExplicitEscortScriptedSay;
                try
                {
                    if (!r.Actor.IsYourPlayer) CharacterAudio.ExplicitEscortScriptedSay = true;
                    if (owner.Audio.PlayStandardTrigger(r.Actor, r.FallbackTrigger, r.Urgent))
                        return 1.65f;
                }
                finally
                {
                    CharacterAudio.ExplicitEscortScriptedSay = prevExplicit;
                }
            }
            return 0f;
        }

        private void TickStationaryLookoutWatch(GameWorld world, Player main, float now)
        {
            if (idleWatchCountThisRaid >= 2) return;
            if (!IsLocalMaleCommander(main)) return;
            if (now - lastCombatAt < 14f)
            {
                stationarySince = -1f;
                return;
            }
            if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) return;
            if (owner?.Audio != null && owner.Audio.IsAnyFriendlySpeakingRightNow) return;

            Vector3 pos = main.Position;
            if (stationarySince < 0f || (pos - lastMovedAnchor).sqrMagnitude > 1.35f * 1.35f)
            {
                lastMovedAnchor = pos;
                stationarySince = now;
                return;
            }

            if (now - stationarySince < 16.5f) return;
            if (!CheckCooldownReady("idle_lookout_watch", now)) return;

            var nearby = CollectNearbyStandingDolls(world, main, 16f);
            if (nearby.Count == 0)
            {
                stationarySince = now;
                return;
            }

            // Dedicated TTS only for Idle_LookoutWatch (no awkward fallback before TTS pack is populated)
            for (int i = 0; i < nearby.Count; i++)
            {
                var d = nearby[i];
                string wav = TryPickDollCompanionWav(d.Cid, "Idle_LookoutWatch");
                if (string.IsNullOrEmpty(wav)) continue;

                idleWatchCountThisRaid++;
                StampCooldown("idle_lookout_watch", now, 180f);
                stationarySince = now;
                lastPrimaryResponderCid = d.Cid;
                pendingRelays.Add(new QueuedRelay
                {
                    Generation = commandGeneration,
                    IsCommandReply = false,
                    CancelOnCombat = true,
                    Urgent = false,
                    FireAt = now + 0.15f,
                    Actor = d.Actor,
                    ExpectedCharId = d.Cid,
                    ExactWav = wav,
                    FallbackTrigger = EPhraseTrigger.None,
                    SceneLabel = "Tactical:LookoutWatch"
                });
                return;
            }
            // No dedicated Idle_LookoutWatch wav ready yet -> recheck calmly later
            stationarySince = now;
        }
        #endregion

        #region 1. Commander Tactical Commands (Hold-Y Command Wheel + EFT Y-menu/F1 Phrases)
        /// <summary>
        /// Called when the player issues a tactical command from the Hold-Y Command Wheel.
        /// Speaks the Commander order FIRST (bespoke Male Commander takes or local Doll voice bank) and then
        /// schedules 1 Primary Doll Reply from the targeted squad/role (+ optional Secondary Wingman chime-in)
        /// strictly after Commander finishes!
        /// </summary>
        internal void HandleCommanderHotkeyOrder(
            Player main,
            string orderKey,
            EPhraseTrigger cmdrFallbackTrigger,
            bool isMajorOrder,
            string wingmanCategory,
            int targetSeatMask = 0)
        {
            if (main == null || owner?.Audio == null || string.IsNullOrEmpty(orderKey)) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world == null) return;

            float now = Time.unscaledTime;
            bool rapidSameOrder = string.Equals(lastCommandKey, orderKey, StringComparison.Ordinal) && (now - lastCommandIssuedAt) < 3.0f;
            bool rapidSwitch = (now - lastCommandIssuedAt) < 0.80f;

            commandGeneration++;
            int myGen = commandGeneration;
            CancelPendingCommandReplies();

            lastCommandIssuedAt = now;
            lastCommandKey = orderKey;

            float cmdrDur = 0f;
            bool localIsCmdr = IsLocalMaleCommander(main);
            if (!rapidSameOrder)
            {
                cmdrDur = localIsCmdr
                    ? PlayCommanderOrderLine(main, orderKey, cmdrFallbackTrigger)
                    : PlayLocalVoiceBankOrderLine(main, cmdrFallbackTrigger);
            }

            // If rapidly switching commands (< 0.80s), add a slight 0.25s settle buffer so double-taps don't chatter
            float baseDelay = cmdrDur > 0.05f ? (cmdrDur + 0.22f) : (rapidSwitch ? 0.30f : 0.18f);
            ScheduleSquadCommandReply(world, main, orderKey, myGen, now + baseDelay, isMajorOrder, wingmanCategory, rapidSameOrder, forcedTargetDoll: null, allowWingmanChime: true, targetSeatMask: targetSeatMask);
        }

        /// <summary>
        /// Called when the player issues a single-doll order (e.g. RequestMedic targeting the nearest Medic).
        /// </summary>
        internal void HandleSingleDollOrder(Player main, EchelonMemberState targetDoll, string orderKey, EPhraseTrigger cmdrFallbackTrigger)
        {
            if (main == null || targetDoll?.Player == null || !targetDoll.IsAlive || targetDoll.IsDowned || owner?.Audio == null)
                return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world == null) return;

            float now = Time.unscaledTime;
            bool rapidSameOrder = string.Equals(lastCommandKey, orderKey, StringComparison.Ordinal) && (now - lastCommandIssuedAt) < 3.0f;

            commandGeneration++;
            int myGen = commandGeneration;
            CancelPendingCommandReplies();
            lastCommandIssuedAt = now;
            lastCommandKey = orderKey;

            float cmdrDur = 0f;
            if (!rapidSameOrder)
            {
                cmdrDur = IsLocalMaleCommander(main)
                    ? PlayCommanderOrderLine(main, orderKey, cmdrFallbackTrigger)
                    : PlayLocalVoiceBankOrderLine(main, cmdrFallbackTrigger);
            }

            float delay = cmdrDur > 0.05f ? (cmdrDur + 0.20f) : 0.18f;
            ScheduleSquadCommandReply(world, main, orderKey, myGen, now + delay, isMajorOrder: false, wingmanCategory: "QuickAck", rapidSameOrder: rapidSameOrder, forcedTargetDoll: targetDoll.Player, allowWingmanChime: false);
        }

        /// <summary>
        /// Called when the player manually speaks ANY EFT Y-menu / F1 tactical phrase (`Player.Say(phrase, demand=true)`).
        /// Commander's own voice is already playing natively; schedules AT MOST ONE Doll reply strictly AFTER Commander finishes
        /// (never a 2nd wingman chime-in, avoiding 3-line chains during gunfights!).
        /// </summary>
        internal void HandleCommanderSpokenPhrase(Player main, EPhraseTrigger phrase, int targetSeatMask = 0)
        {
            if (main == null || owner?.Audio == null) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world == null) return;
            if (!TryMapSpokenPhraseToCommandSlot(phrase, out string slotKey, out bool isMajor, out string wingCat))
                return;

            float now = Time.unscaledTime;
            bool rapidSame = string.Equals(lastCommandKey, slotKey, StringComparison.Ordinal) && (now - lastCommandIssuedAt) < 3.0f;

            commandGeneration++;
            int myGen = commandGeneration;
            CancelPendingCommandReplies();
            lastCommandIssuedAt = now;
            lastCommandKey = slotKey;

            awaitingCommandPhrase = phrase;
            awaitingCmdrClipGen = myGen;
            awaitingCmdrClipSince = now;

            // Stop and HoldFire are squad orders. A nearby hostile is not proof that
            // the player asked anyone to surrender. Repeat replays the actual speaker.
            if (slotKey == "RepeatLast")
            {
                var previous = lastSpokenReply;
                if (previous == null || now - lastSpokenReplyAt > 15f || !CanRelay(previous.Actor)) return;
                pendingRelays.Add(new QueuedRelay
                {
                    Generation = myGen, IsCommandReply = true, FireAt = now + 1.45f,
                    Actor = previous.Actor, ExpectedCharId = previous.ExpectedCharId,
                    ExactWav = previous.ExactWav, FallbackTrigger = EPhraseTrigger.None,
                    SceneLabel = "Tactical:Repeat"
                });
                return;
            }
            ScheduleSquadCommandReply(world, main, slotKey, myGen, now + 1.45f, isMajor, wingCat, rapidSame,
                forcedTargetDoll: null, allowWingmanChime: false, targetSeatMask: targetSeatMask);
        }
        private float PlayLocalVoiceBankOrderLine(Player main, EPhraseTrigger fallbackTrigger)
        {
            if (main == null || owner?.Audio == null ||
                fallbackTrigger == EPhraseTrigger.None || fallbackTrigger == EPhraseTrigger.PhraseNone)
                return 0f;
            string bankWav = owner.Audio.TryPickReadyVoiceBankClip(main, fallbackTrigger.ToString());
            if (!string.IsNullOrEmpty(bankWav) && owner.Audio.PlayExactRelativeClip(main, bankWav, urgent: true, out float fbDur, "Tactical:CmdrOrder"))
                return fbDur;
            return 0f;
        }

        private float PlayCommanderOrderLine(Player main, string orderKey, EPhraseTrigger fallbackTrigger)
        {
            if (main == null || owner?.Audio == null) return 0f;
            string wav = TryPickArrayTake(manifest?.cmdr_command_calls, orderKey, "cmdr_cmd:" + orderKey);
            if (!string.IsNullOrEmpty(wav) && owner.Audio.PlayExactRelativeClip(main, wav, urgent: true, out float dur, "Tactical:CmdrOrder"))
                return dur;

            return PlayLocalVoiceBankOrderLine(main, fallbackTrigger);
        }

        private void ScheduleSquadCommandReply(
            GameWorld world,
            Player main,
            string slotKey,
            int gen,
            float fireAt,
            bool isMajorOrder,
            string wingmanCategory,
            bool rapidSameOrder,
            Player forcedTargetDoll,
            bool allowWingmanChime = true,
            int targetSeatMask = 0)
        {
            List<(string Cid, Player Actor, float Score)> candidates;
            if (forcedTargetDoll != null)
            {
                string fCid = owner.AudioChoice(forcedTargetDoll)?.Character?.id ?? "";
                if (!CanRelay(forcedTargetDoll) || !DollAffinityStore.IsPlayableDollId(fCid)) return;
                candidates = new List<(string, Player, float)>(1) { (fCid, forcedTargetDoll, 0f) };
            }
            else
            {
                // Squad-wide orders work over radio up to 80m, prioritizing targeted role/seats & rotating speakers!
                candidates = CollectNearbyStandingDolls(world, main, 80f, targetSeatMask: targetSeatMask, requireVoice: true);
            }
            if (candidates.Count == 0) return;

            bool localIsCmdr = IsLocalMaleCommander(main);
            var primary = candidates[0];
            string primaryWav = PickCommandReply(primary.Cid, slotKey, localIsCmdr, rapidSameOrder);
            EPhraseTrigger primaryFb = localIsCmdr ? ResolveFallbackReplyTrigger(slotKey) : EPhraseTrigger.None;
            if (string.IsNullOrEmpty(primaryWav) && primaryFb == EPhraseTrigger.None) return;

            var relay = new QueuedRelay
            {
                Generation = gen,
                IsCommandReply = true,
                CancelOnCombat = false,
                Urgent = isMajorOrder,
                FireAt = fireAt,
                Actor = primary.Actor,
                ExpectedCharId = primary.Cid,
                ExactWav = primaryWav,
                FallbackTrigger = primaryFb,
                SceneLabel = "Tactical:Reply:" + slotKey
            };

            lastPrimaryResponderCid = primary.Cid;

            // Optional Secondary Wingman short chime-in ONLY for explicit Alt+Num hotkey orders:
            //   - Major orders: 100% when >=2 standing dolls within 42m
            //   - Routine orders: 22% probability (with 20s wingman CD so it stays lively & never noisy!)
            float now = Time.unscaledTime;
            bool allowWingman = allowWingmanChime && slotKey != "QuickAck" && forcedTargetDoll == null && !rapidSameOrder && candidates.Count >= 2 &&
                                (isMajorOrder || ((now - lastWingmanChimeAt) >= 20.0f && UnityEngine.Random.value < 0.22f));
            if (allowWingman)
            {
                (string Cid, Player Actor, float Score) wingPick = default;
                bool foundWing = false;
                for (int i = 1; i < candidates.Count; i++)
                {
                    var c = candidates[i];
                    if ((c.Actor.Position - main.Position).sqrMagnitude > 42f * 42f) continue;
                    wingPick = c;
                    foundWing = true;
                    if (!string.Equals(c.Cid, lastWingmanResponderCid, StringComparison.Ordinal))
                        break;
                }
                if (foundWing)
                {
                    string wingWav = TryPickWingmanChimeWav(wingPick.Cid, wingmanCategory, !localIsCmdr)
                                     ?? TryPickWingmanChimeWav(wingPick.Cid, "QuickAck", !localIsCmdr);
                    EPhraseTrigger wingFb = localIsCmdr ? ResolveFallbackWingmanTrigger(wingmanCategory, primaryFb) : EPhraseTrigger.None;
                    relay.FollowUpWingman = new QueuedRelay
                    {
                        Generation = gen,
                        IsCommandReply = true,
                        CancelOnCombat = false,
                        Urgent = false,
                        FireAt = fireAt + 1.8f, // snapped accurately to primaryDur + 0.22s upon primary playback
                        Actor = wingPick.Actor,
                        ExpectedCharId = wingPick.Cid,
                        ExactWav = wingWav,
                        FallbackTrigger = wingFb,
                        SceneLabel = "Tactical:Wingman:" + wingmanCategory
                    };
                    lastWingmanResponderCid = wingPick.Cid;
                }
            }

            pendingRelays.Add(relay);
        }

        // Dedicated command, then a neutral acknowledgement by the SAME actor.
        // A filtered pool must never fall through to a generic address-bearing Roger.
        private string PickCommandReply(string cid, string slot, bool commander, bool rapid)
        {
            if (rapid || slot == "QuickAck")
                return TryPickWingmanChimeWav(cid, "QuickAck", !commander);
            if (slot == "Cover") return TryPickWingmanChimeWav(cid, "Cover", !commander);
            var wav = TryPickDollCommandReplyWav(cid, slot, !commander);
            if (wav == null && !commander)
                wav = TryPickWingmanChimeWav(cid, "QuickAck", true);
            return wav;
        }

        internal string TryPickNeutralBankReply(string cid, string trigger)
        {
            switch (trigger)
            {
                case "Ready": case "Greetings":
                    return TryPickDollCommandReplyWav(cid, "Cmd_GreetingOrReady", true) ??
                           TryPickWingmanChimeWav(cid, "QuickAck", true);
                case "Roger": return TryPickWingmanChimeWav(cid, "QuickAck", true);
                case "Covering": return TryPickWingmanChimeWav(cid, "Cover", true);
                case "SniperPhrase": return TryPickDollCommandReplyWav(cid, "Cmd_CalloutSniper", true);
                default: return null;
            }
        }

        internal void QueueRescuerReply(Player rescuer, Player rescued)
        {
            if (!CanRelay(rescuer) || !IsLocalMaleCommander(rescued) || !rescued.IsYourPlayer ||
                Gfl2Ref.Same(rescuer, rescued)) return;
            string cid = owner.AudioChoice(rescuer)?.Character?.id;
            if (!DollAffinityStore.IsPlayableDollId(cid)) return;
            string reply = TryPickDollCommandReplyWav(cid, "Cmd_ThankYou");
            if (string.IsNullOrEmpty(reply)) return;
            owner.Audio.TryGetLocalSpeechRemaining(out float remaining);
            pendingRelays.Add(new QueuedRelay
            {
                Generation = commandGeneration, CancelOnCombat = true,
                FireAt = Time.unscaledTime + Mathf.Max(0.5f, remaining) + 0.22f,
                Actor = rescuer, ExpectedCharId = cid, ExactWav = reply,
                FallbackTrigger = EPhraseTrigger.None, SceneLabel = "Companion:RescueThanks"
            });
        }
        private void CancelPendingCommandReplies()
        {
            for (int i = pendingRelays.Count - 1; i >= 0; i--)
            {
                if (pendingRelays[i].IsCommandReply)
                    pendingRelays.RemoveAt(i);
            }
        }

        private static bool TryMapSpokenPhraseToCommandSlot(EPhraseTrigger phrase, out string slotKey, out bool isMajor, out string wingmanCat)
        {
            isMajor = false;
            wingmanCat = "QuickAck";
            switch (phrase)
            {
                case EPhraseTrigger.Silence:
                case EPhraseTrigger.HoldFire:
                    slotKey = "Order_FollowHoldFire"; wingmanCat = "Stealth"; return true;
                case EPhraseTrigger.Fire:
                    slotKey = "Order_FollowFire"; wingmanCat = "Assault"; return true;
                case EPhraseTrigger.FollowMe:
                case EPhraseTrigger.Regroup:
                case EPhraseTrigger.GetBack:
                    slotKey = "Order_EmergencyRegroup"; isMajor = true; wingmanCat = "Movement"; return true;
                case EPhraseTrigger.GoForward:
                    slotKey = "Order_MoveToPoint"; wingmanCat = "Movement"; return true;
                case EPhraseTrigger.HoldPosition:
                case EPhraseTrigger.Stop:
                case EPhraseTrigger.GetInCover:
                    slotKey = "Order_HoldPosition"; wingmanCat = "Defense"; return true;
                case EPhraseTrigger.Gogogo:
                    slotKey = "Order_PushAssault"; isMajor = true; wingmanCat = "Assault"; return true;

                case EPhraseTrigger.Spreadout:
                case EPhraseTrigger.Look:
                case EPhraseTrigger.DontKnow:
                case EPhraseTrigger.LockedDoor:
                case EPhraseTrigger.Cooperation:
                case EPhraseTrigger.Roger:
                    slotKey = "QuickAck"; return true;
                case EPhraseTrigger.Repeat:
                    slotKey = "RepeatLast"; return true;
                case EPhraseTrigger.Suppress:
                    slotKey = "Cover"; wingmanCat = "Cover"; return true;
                case EPhraseTrigger.CoverMe:
                    slotKey = "Cmd_CoverMe"; isMajor = true; wingmanCat = "Cover"; return true;
                case EPhraseTrigger.Covering:
                    slotKey = "Cmd_Covering"; wingmanCat = "Movement"; return true;

                case EPhraseTrigger.LeftFlank:
                case EPhraseTrigger.RightFlank:
                case EPhraseTrigger.InTheFront:
                case EPhraseTrigger.OnSix:
                case EPhraseTrigger.LocateHostiles:
                case EPhraseTrigger.Scav:
                case EPhraseTrigger.NoisePhrase:
                case EPhraseTrigger.Warning:
                case EPhraseTrigger.OnFirstContact:
                    slotKey = "Cmd_CalloutEnemy"; wingmanCat = "Assault"; return true;
                case EPhraseTrigger.SniperPhrase:
                    slotKey = "Cmd_CalloutSniper"; isMajor = true; wingmanCat = "Defense"; return true;
                case EPhraseTrigger.Clear:
                    slotKey = "Cmd_CalloutClear"; wingmanCat = "Movement"; return true;

                case EPhraseTrigger.NeedHelp:
                    slotKey = "Cmd_NeedHelp"; isMajor = true; wingmanCat = "Cover"; return true;
                case EPhraseTrigger.NeedMedkit:
                    slotKey = "Cmd_NeedSupply"; wingmanCat = "Cover"; return true;
                case EPhraseTrigger.NeedAmmo:
                case EPhraseTrigger.NeedFrag:
                case EPhraseTrigger.NeedWeapon:
                case EPhraseTrigger.NeedSniper:
                    slotKey = "QuickAck"; return true;

                case EPhraseTrigger.OpenDoor:
                    slotKey = "Cmd_DoorAction"; wingmanCat = "Movement"; return true;

                case EPhraseTrigger.GoLoot:
                case EPhraseTrigger.LootBody:
                case EPhraseTrigger.LootContainer:
                case EPhraseTrigger.CheckHim:
                case EPhraseTrigger.LootGeneric:
                case EPhraseTrigger.OnLoot:
                    slotKey = "Cmd_LootCover"; wingmanCat = "Defense"; return true;

                case EPhraseTrigger.GoodWork:
                case EPhraseTrigger.OnGoodWork:
                    slotKey = "Cmd_GoodWork"; wingmanCat = "QuickAck"; return true;
                case EPhraseTrigger.Negative:
                case EPhraseTrigger.BadWork:
                    slotKey = "Cmd_NegativeOrBad"; wingmanCat = "QuickAck"; return true;
                case EPhraseTrigger.Greetings:
                case EPhraseTrigger.Ready:
                    slotKey = "Cmd_GreetingOrReady"; wingmanCat = "QuickAck"; return true;

                default:
                    slotKey = null;
                    return false;
            }
        }

        private static EPhraseTrigger ResolveFallbackReplyTrigger(string slotKey)
        {
            switch (slotKey)
            {
                case "Order_FollowHoldFire": return EPhraseTrigger.Silence;
                case "Order_MoveToPoint": return EPhraseTrigger.Going;
                case "Order_PushAssault": return EPhraseTrigger.Ready;
                case "Order_HoldPosition": return EPhraseTrigger.OnPosition;
                case "Order_FreeHunt": return EPhraseTrigger.OnYourOwn;
                case "Cmd_CoverMe":
                case "Cmd_NeedHelp":
                case "Cmd_NeedSupply":
                case "Cmd_LootCover": return EPhraseTrigger.Covering;
                case "Cmd_CalloutClear": return EPhraseTrigger.Clear;
                case "Cmd_GoodWork":
                case "Cmd_ThankYou": return EPhraseTrigger.Roger;
                case "Cmd_GreetingOrReady": return EPhraseTrigger.Ready;
                default: return EPhraseTrigger.Roger;
            }
        }

        private static EPhraseTrigger ResolveFallbackWingmanTrigger(string wingmanCat, EPhraseTrigger primaryFb)
        {
            EPhraseTrigger candidate =
                wingmanCat == "Cover" ? EPhraseTrigger.Covering :
                wingmanCat == "Assault" ? EPhraseTrigger.Ready :
                wingmanCat == "Defense" ? EPhraseTrigger.OnPosition :
                wingmanCat == "Stealth" ? EPhraseTrigger.Roger :
                EPhraseTrigger.Roger;
            if (candidate == primaryFb)
                candidate = primaryFb == EPhraseTrigger.Roger ? EPhraseTrigger.Ready : EPhraseTrigger.Roger;
            return candidate;
        }
        #endregion

        #region 2. Solo-to-Interactive Companion Upgrade & Reverse Commander Replies
        /// <summary>
        /// Called by `Gfl2InteractionEngine.TryPlayCmdrEaster` whenever a Commander solo easter egg
        /// (10 map briefings, loot, empty boxes, weather, NVG, overweight, low mag, clutch, 5-kill, headshot, final-5s exfil)
        /// is about to play. If any alive GFL2 doll is within 32m, returns a matching Turn-2 Doll Reply!
        /// </summary>
        internal bool TryResolveCompanionTurnForCmdrEaster(
            GameWorld world,
            Player main,
            string easterKey,
            out Player replyDoll,
            out string replyCid,
            out string replyWav, VoiceFacts facts = VoiceFacts.None)
        {
            replyDoll = null;
            replyCid = null;
            replyWav = null;
            if (world == null || main == null || string.IsNullOrEmpty(easterKey)) return false;

            bool isMapBriefing = easterKey.StartsWith("Map_", StringComparison.OrdinalIgnoreCase);
            var nearby = CollectNearbyStandingDolls(world, main, isMapBriefing ? 68f : 48f, requireVoice: true);
            if (nearby.Count == 0) return false;

            // Tier 1: Map-specific briefing reply (`doll_map_briefing_replies[Map_X][cid]`)
            if (isMapBriefing && manifest?.doll_map_briefing_replies != null &&
                manifest.doll_map_briefing_replies.TryGetValue(easterKey, out var perDollMap) && perDollMap != null)
            {
                for (int i = 0; i < nearby.Count; i++)
                {
                    var d = nearby[i];
                    string wav = TryPickArrayTake(perDollMap, d.Cid, "map_reply:" + easterKey + ":" + d.Cid);
                    if (!string.IsNullOrEmpty(wav))
                    {
                        replyDoll = d.Actor;
                        replyCid = d.Cid;
                        replyWav = wav;
                        lastPrimaryResponderCid = d.Cid;
                        return true;
                    }
                }
            }

            // Tier 2: Dedicated `doll_companion_reactions[cid][reactionSlot]`
            string reactionSlot = MapCmdrEasterKeyToCompanionSlot(easterKey);
            if (!string.IsNullOrEmpty(reactionSlot))
            {
                for (int i = 0; i < nearby.Count; i++)
                {
                    var d = nearby[i];
                    string wav = TryPickDollCompanionWav(d.Cid, reactionSlot, facts: facts);
                    if (!string.IsNullOrEmpty(wav))
                    {
                        replyDoll = d.Actor;
                        replyCid = d.Cid;
                        replyWav = wav;
                        lastPrimaryResponderCid = d.Cid;
                        return true;
                    }
                }
            }

            // Tier 3: Clean semantic fallback to existing voice bank ONLY for slots with natural matches
            // (Map briefings -> Ready/Roger; Kill highlights -> GoodWork; others wait for dedicated TTS!)
            if (owner?.Audio != null)
            {
                string[] fbTriggers = null;
                if (isMapBriefing) fbTriggers = new[] { "Ready", "Roger" };
                else if (easterKey == "KillStreak_5" || easterKey == "LongHeadshot") fbTriggers = new[] { "GoodWork", "OnGoodWork" };
                else if (easterKey == "LowMag_Check") fbTriggers = new[] { "Covering" };

                if (fbTriggers != null)
                {
                    for (int i = 0; i < nearby.Count; i++)
                    {
                        var d = nearby[i];
                        string fbWav = owner.Audio.TryPickReadyVoiceBankClip(d.Actor, fbTriggers);
                        if (!string.IsNullOrEmpty(fbWav))
                        {
                            replyDoll = d.Actor;
                            replyCid = d.Cid;
                            replyWav = fbWav;
                            lastPrimaryResponderCid = d.Cid;
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Called by `CharacterAudio.MapVoice` right after a LocalPlayer clip begins playing.
        /// 1) Snaps any pending command reply to the exact `clipDuration + 0.22s` boundary.
        /// 2) Automatically attaches a contextual Doll Companion Turn-2 reaction to Commander's combat actions
        ///    when a standing doll is within 32m (subject to clean per-category anti-noise cooldowns).
        /// </summary>
        internal void NotifyLocalClipPlayed(Player main, EPhraseTrigger displayTrigger, string effectiveKey, float clipDuration, string callSource)
        {
            if (main == null || owner?.Audio == null) return;
            float now = Time.unscaledTime;
            float clampedDur = Mathf.Clamp(clipDuration, 0.40f, 12.0f);

            // 1. Snap any pending command reply triggered by EFT.Say to exact clip duration!
            if (awaitingCmdrClipGen == commandGeneration && displayTrigger == awaitingCommandPhrase && (now - awaitingCmdrClipSince) <= 1.4f)
            {
                awaitingCmdrClipGen = -1;
                for (int i = 0; i < pendingRelays.Count; i++)
                {
                    var r = pendingRelays[i];
                    if (r.IsCommandReply && r.Generation == commandGeneration)
                        r.FireAt = now + clampedDur + 0.22f;
                }
                return;
            }

            // Do not pile companion reactions onto InteractionV2 / Tactical Director turns themselves
            if (!string.IsNullOrEmpty(callSource) &&
                (callSource.StartsWith("Mod.InteractionV2", StringComparison.Ordinal) ||
                 effectiveKey.StartsWith("Tactical:", StringComparison.Ordinal)))
                return;

            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world == null || Gfl2Cast.Is<HideoutGameWorld>(world) || !Rendering.RaidWorldReady.IsBattleRaid) return;
            if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) return;

            // 2. Map Commander's solo combat/status action to a contextual Doll Companion reaction!
            //    Strictly gated to Male Commander so Pure-Doll / Vanilla leads are never addressed as "指挥官"!
            if (!IsLocalMaleCommander(main)) return;
            if (!TryMapLocalActionToCompanionSlot(effectiveKey, displayTrigger, out string compSlot, out float cdSec, out EPhraseTrigger safeFallback, out bool cancelOnCombat))
                return;
            if (!CheckCooldownReady("comp:" + compSlot, now))
                return;

            // Cap non-command companion queue depth to 1 so gunfights never stack multiple delayed companion reactions!
            bool isUrgentComp = compSlot == "FriendlyFire_Apology" || compSlot == "Cmdr_HurtOrTrauma";
            if (!isUrgentComp)
            {
                for (int i = 0; i < pendingRelays.Count; i++)
                {
                    if (!pendingRelays[i].IsCommandReply)
                        return;
                }
            }

            string shooterId = compSlot == "FriendlyFire_Apology" ? WardrobeVoiceEvents.CurrentFriendlyShooterId : null;
            if (compSlot == "FriendlyFire_Apology" && string.IsNullOrEmpty(shooterId)) return;
            var nearby = CollectNearbyStandingDolls(world, main, 46f, requiredProfile: shooterId, requireVoice: true);
            if (nearby.Count == 0) return;

            Player chosenActor = null;
            string chosenCid = null;
            string chosenWav = null;

            for (int i = 0; i < nearby.Count; i++)
            {
                var d = nearby[i];
                string wav = TryPickDollCompanionWav(d.Cid, compSlot);
                if (!string.IsNullOrEmpty(wav))
                {
                    chosenActor = d.Actor;
                    chosenCid = d.Cid;
                    chosenWav = wav;
                    break;
                }
            }

            // Only use semantic voice-bank fallback on slots where existing clips genuinely fit (e.g. Covering on Reload/Heal)
            if (chosenActor == null && safeFallback != EPhraseTrigger.None)
            {
                // Keep fallback frequency tasteful so existing 1-clip triggers never feel repetitive before TTS arrives
                if (compSlot == "Cmdr_Reload" && UnityEngine.Random.value > 0.45f) return;
                if (compSlot == "Cmdr_GrenadeThrow" && UnityEngine.Random.value > 0.40f) return;
                chosenActor = nearby[0].Actor;
                chosenCid = nearby[0].Cid;
            }

            if (chosenActor == null) return;

            StampCooldown("comp:" + compSlot, now, cdSec);
            lastPrimaryResponderCid = chosenCid;
            pendingRelays.Add(new QueuedRelay
            {
                Generation = commandGeneration,
                IsCommandReply = false,
                CancelOnCombat = cancelOnCombat,
                Urgent = compSlot == "FriendlyFire_Apology" || compSlot == "Cmdr_HurtOrTrauma",
                FireAt = now + clampedDur + 0.24f,
                Actor = chosenActor,
                ExpectedCharId = chosenCid,
                ExactWav = chosenWav,
                FallbackTrigger = string.IsNullOrEmpty(chosenWav) ? safeFallback : EPhraseTrigger.None,
                SceneLabel = "Companion:" + compSlot
            });
        }

        /// <summary>
        /// Called by `CharacterAudio.MapVoice` right after an Escort Doll speaks.
        /// Triggers Reverse Commander -> Doll responses (e.g. Commander covers a reloading doll, apologizes on
        /// accidental friendly fire, or reassures a hurt/healing doll) strictly when playing as Male Commander!
        /// </summary>
        internal void NotifyDollClipPlayed(Player doll, EPhraseTrigger displayTrigger, string effectiveKey, float clipDuration, string callSource)
        {
            if (doll == null || owner?.Audio == null) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = world?.MainPlayer;
            if (world == null || main == null || Gfl2Ref.Same(doll, main)) return;
            if (!IsLocalMaleCommander(main)) return;
            if (main.HealthController == null || !main.HealthController.IsAlive) return;
            if (Gfl2InteractionEngine.Instance != null && Gfl2InteractionEngine.Instance.IsSequencePlaying) return;
            if ((doll.Position - main.Position).sqrMagnitude > 26f * 26f) return;

            if (!string.IsNullOrEmpty(callSource) && callSource.StartsWith("Mod.InteractionV2", StringComparison.Ordinal))
                return;

            float now = Time.unscaledTime;
            string reverseSlot = null;
            float cdSec = 26f;
            EPhraseTrigger cmdrFallback = EPhraseTrigger.None;
            bool urgent = false;

            if (displayTrigger == EPhraseTrigger.FriendlyFire && WardrobeVoiceEvents.IsRecentlyHitByLocal(doll.ProfileId))
            {
                reverseSlot = "Apology_FriendlyFire";
                cdSec = 14f;
                urgent = true;
            }
            else if (displayTrigger == EPhraseTrigger.OnWeaponReload)
            {
                reverseSlot = "Ack_DollReload";
                cdSec = 58f;
                cmdrFallback = EPhraseTrigger.Covering;
            }
            else if (displayTrigger == EPhraseTrigger.HurtHeavy || displayTrigger == EPhraseTrigger.StartHeal)
            {
                reverseSlot = "Ack_DollHealOrHurt";
                cdSec = 48f;
            }

            if (string.IsNullOrEmpty(reverseSlot)) return;
            if (!CheckCooldownReady("cmdr_rev:" + reverseSlot, now)) return;

            string wav = TryPickArrayTake(manifest?.cmdr_reverse_replies, reverseSlot, "cmdr_rev:" + reverseSlot);
            if (string.IsNullOrEmpty(wav))
            {
                if (cmdrFallback == EPhraseTrigger.None || UnityEngine.Random.value > 0.35f)
                    return;
            }

            StampCooldown("cmdr_rev:" + reverseSlot, now, cdSec);
            float clampedDur = Mathf.Clamp(clipDuration, 0.40f, 6.0f);
            pendingRelays.Add(new QueuedRelay
            {
                Generation = commandGeneration,
                IsCommandReply = false,
                CancelOnCombat = false,
                Urgent = urgent,
                FireAt = now + clampedDur + 0.24f,
                Actor = main,
                ExpectedCharId = DollAffinityStore.CommanderCharId,
                ExactWav = wav,
                FallbackTrigger = string.IsNullOrEmpty(wav) ? cmdrFallback : EPhraseTrigger.None,
                SceneLabel = "CommanderReply:" + reverseSlot
            });
        }

        /// <summary>
        /// Triggers Male Commander's `Praise_DollRescueSave` reverse reply when an escort doll revives an ally near
        /// Commander, or revives Commander during rapid-revive cooldown.
        /// </summary>
        internal void TryQueuePostRescuePraise(Player rescuer, Player rescued, float delaySec = 1.85f)
        {
            if (rescuer == null || rescued == null || owner?.Audio == null) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = world?.MainPlayer;
            if (world == null || main == null || Gfl2Ref.Same(rescuer, main)) return;
            if (!IsLocalMaleCommander(main)) return;
            if (main.HealthController == null || !main.HealthController.IsAlive) return;
            if ((rescuer.Position - main.Position).sqrMagnitude > 34f * 34f) return;

            float now = Time.unscaledTime;
            if (!CheckCooldownReady("cmdr_rev:Praise_DollRescueSave", now)) return;

            string wav = TryPickArrayTake(manifest?.cmdr_reverse_replies, "Praise_DollRescueSave", "cmdr_rev:Praise_DollRescueSave");
            if (string.IsNullOrEmpty(wav)) return;

            StampCooldown("cmdr_rev:Praise_DollRescueSave", now, 42f);
            pendingRelays.Add(new QueuedRelay
            {
                Generation = commandGeneration,
                IsCommandReply = false,
                CancelOnCombat = false,
                Urgent = false,
                FireAt = now + Mathf.Clamp(delaySec, 0.45f, 9.5f),
                Actor = main,
                ExpectedCharId = DollAffinityStore.CommanderCharId,
                ExactWav = wav,
                FallbackTrigger = EPhraseTrigger.None,
                SceneLabel = "CommanderReply:Praise_DollRescueSave"
            });
        }

        /// <summary>
        /// Triggers a multi-doll `Protect_Commander` reaction when Commander takes a heavy burst hit (>= 18 HP)
        /// in a 2-4 doll squad (or standard affinity duo).
        /// </summary>
        internal bool TryTriggerProtectCommander(GameWorld world, Player main)
        {
            if (world == null || main == null || owner?.Audio == null) return false;
            if (!IsLocalMaleCommander(main)) return false;
            float now = Time.unscaledTime;
            if (!CheckCooldownReady("protect_cmdr_squad", now)) return false;

            var nearby = CollectNearbyStandingDolls(world, main, 28f);
            if (nearby.Count == 0) return false;

            Player chosen = null;
            string chosenCid = null;
            string chosenWav = null;
            for (int i = 0; i < nearby.Count; i++)
            {
                var d = nearby[i];
                string wav = TryPickDollCompanionWav(d.Cid, "Protect_Commander");
                if (!string.IsNullOrEmpty(wav))
                {
                    chosen = d.Actor;
                    chosenCid = d.Cid;
                    chosenWav = wav;
                    break;
                }
            }

            if (chosen == null)
            {
                chosen = nearby[0].Actor;
                chosenCid = nearby[0].Cid;
            }

            StampCooldown("protect_cmdr_squad", now, 26f);
            lastPrimaryResponderCid = chosenCid;
            pendingRelays.Add(new QueuedRelay
            {
                Generation = commandGeneration,
                IsCommandReply = false,
                CancelOnCombat = false,
                Urgent = true,
                FireAt = now + 0.35f,
                Actor = chosen,
                ExpectedCharId = chosenCid,
                ExactWav = chosenWav,
                FallbackTrigger = string.IsNullOrEmpty(chosenWav) ? EPhraseTrigger.Covering : EPhraseTrigger.None,
                SceneLabel = "Companion:Protect_Commander"
            });
            return true;
        }

        /// <summary>
        /// Triggers dedicated `[F]` Doll Backpack open & close companion lines (`Bag_Open` / `Bag_Close`),
        /// with optional Commander `Ack_BagClose` when closing the pack.
        /// </summary>
        internal void HandleDollBackpackEvent(Player main, EchelonMemberState doll, bool opened)
        {
            if (main == null || doll?.Player == null || !doll.IsAlive || doll.IsDowned || owner?.Audio == null)
                return;
            string cid = owner.AudioChoice(doll.Player)?.Character?.id ?? "";
            if (!DollAffinityStore.IsPlayableDollId(cid)) return;

            FacialExpressionEngine.NotifyCompanionScene(doll.Player, opened ? "Companion:Bag_Open" : "Companion:Bag_Close", cid);

            float now = Time.unscaledTime;
            string cdKey = (opened ? "bag_open:" : "bag_close:") + cid;
            if (!CheckCooldownReady(cdKey, now)) return;

            bool localIsCmdr = IsLocalMaleCommander(main);
            string slot = opened ? "Bag_Open" : "Bag_Close";
            string wav = localIsCmdr
                ? TryPickDollCompanionWav(cid, slot)
                : TryPickDollCompanionWav(cid, slot, requireNoCommanderAddress: true);
            if (string.IsNullOrEmpty(wav))
            {
                // Preserve clean Ready line on open; keep close quiet when no matching line exists
                if (!opened) return;
                StampCooldown(cdKey, now, 10f);
                owner.Audio.PlayStandardTrigger(doll.Player, EPhraseTrigger.Ready, urgent: false);
                return;
            }

            StampCooldown(cdKey, now, opened ? 12f : 18f);
            var relay = new QueuedRelay
            {
                Generation = commandGeneration,
                IsCommandReply = false,
                CancelOnCombat = false,
                Urgent = false,
                FireAt = now + 0.08f,
                Actor = doll.Player,
                ExpectedCharId = cid,
                ExactWav = wav,
                FallbackTrigger = EPhraseTrigger.None,
                SceneLabel = "Companion:" + slot
            };

            // Optional brief Commander thanks on bag close (only when dedicated Ack_BagClose TTS exists)
            if (!opened && IsLocalMaleCommander(main) && CheckCooldownReady("cmdr_rev:Ack_BagClose", now))
            {
                string cmdrCloseWav = TryPickArrayTake(manifest?.cmdr_reverse_replies, "Ack_BagClose", "cmdr_rev:Ack_BagClose");
                if (!string.IsNullOrEmpty(cmdrCloseWav))
                {
                    StampCooldown("cmdr_rev:Ack_BagClose", now, 45f);
                    relay.FollowUpWingman = new QueuedRelay
                    {
                        Generation = commandGeneration,
                        IsCommandReply = false,
                        CancelOnCombat = true,
                        Urgent = false,
                        FireAt = now + 1.8f,
                        Actor = main,
                        ExpectedCharId = DollAffinityStore.CommanderCharId,
                        ExactWav = cmdrCloseWav,
                        FallbackTrigger = EPhraseTrigger.None,
                        SceneLabel = "CommanderReply:Ack_BagClose"
                    };
                }
            }

            pendingRelays.Add(relay);
        }
        #endregion

        #region Internal Helpers & Pool Resolution
        private static string MapCmdrEasterKeyToCompanionSlot(string easterKey)
        {
            if (string.IsNullOrEmpty(easterKey)) return null;
            if (easterKey.StartsWith("Map_", StringComparison.OrdinalIgnoreCase)) return "Cmdr_MapBriefing";
            switch (easterKey)
            {
                case "Loot_Gold": return "Cmdr_LootGold";
                case "Loot_Tech": return "Cmdr_LootTech";
                case "Loot_Med": return "Cmdr_LootMed";
                case "Loot_Booze":
                case "Loot_Food": return "Cmdr_LootFoodBooze";
                case "EmptyBox_3x": return "Cmdr_EmptyBox3x";
                case "Overweight": return "Cmdr_Overweight";
                case "Weather_RainFog": return "Cmdr_WeatherRainFog";
                case "Night_NVG": return "Cmdr_NightNvg";
                case "LowMag_Check": return "Cmdr_LowMag";
                case "Clutch_Survival": return "Cmdr_ClutchSurvival";
                case "KillStreak_5":
                case "LongHeadshot": return "Cmdr_KillHighlight";
                case "Exfil_Final5s": return "Cmdr_ExfilFinal5s";
                default: return null;
            }
        }

        private static bool TryMapLocalActionToCompanionSlot(
            string effKey,
            EPhraseTrigger trigger,
            out string compSlot,
            out float cooldownSec,
            out EPhraseTrigger safeFallback,
            out bool cancelOnCombat)
        {
            compSlot = null;
            cooldownSec = 22f;
            safeFallback = EPhraseTrigger.None;
            cancelOnCombat = false;

            if (effKey == "OnWeaponReload" || trigger == EPhraseTrigger.OnWeaponReload)
            {
                compSlot = "Cmdr_Reload"; cooldownSec = 48f; safeFallback = EPhraseTrigger.Covering; cancelOnCombat = false; return true;
            }
            if (effKey == "OnWeaponJammed" || effKey == "OnWeaponMisfired" || effKey == "WeaponBroken" ||
                effKey == "OnOutOfAmmo" ||
                trigger == EPhraseTrigger.OnWeaponJammed || trigger == EPhraseTrigger.OnWeaponMisfired || trigger == EPhraseTrigger.OnOutOfAmmo)
            {
                compSlot = "Cmdr_JamOrEmpty"; cooldownSec = 24f; safeFallback = EPhraseTrigger.Covering; return true;
            }
            if (effKey == "HurtHeavy" || effKey == "LegBroken" || effKey == "HandBroken" || effKey == "HeavyBleeding" ||
                trigger == EPhraseTrigger.HurtHeavy)
            {
                compSlot = "Cmdr_HurtOrTrauma"; cooldownSec = 28f; safeFallback = EPhraseTrigger.None; return true;
            }
            if (effKey == "StartHeal" || trigger == EPhraseTrigger.StartHeal)
            {
                compSlot = "Cmdr_StartHeal"; cooldownSec = 48f; safeFallback = EPhraseTrigger.Covering; return true;
            }
            if (effKey == "NeedArmor")
            {
                compSlot = "Cmdr_ArmorBroken"; cooldownSec = 45f; safeFallback = EPhraseTrigger.None; return true;
            }
            if (effKey == "Dehydrated" || effKey == "Exhausted" || effKey == "Frozen")
            {
                compSlot = "Cmdr_StatusTired"; cooldownSec = 75f; safeFallback = EPhraseTrigger.None; cancelOnCombat = true; return true;
            }
            if (effKey == "OnGrenade" || trigger == EPhraseTrigger.OnGrenade)
            {
                compSlot = "Cmdr_GrenadeThrow"; cooldownSec = 42f; safeFallback = EPhraseTrigger.Roger; return true;
            }
            if (effKey == "Boss" || effKey == "Cultist" || effKey == "SniperPhrase" || effKey == "Btr")
            {
                compSlot = "Cmdr_SpotThreat"; cooldownSec = 55f; safeFallback = EPhraseTrigger.Ready; return true;
            }
            if (effKey == "OnSwitchToMeleeWeapon")
            {
                compSlot = "Cmdr_MeleeSwitch"; cooldownSec = 45f; safeFallback = EPhraseTrigger.None; return true;
            }
            if (effKey == "FriendlyFire" || trigger == EPhraseTrigger.FriendlyFire)
            {
                compSlot = "FriendlyFire_Apology"; cooldownSec = 14f; safeFallback = EPhraseTrigger.None; return true;
            }
            return false;
        }

        private bool IsLocalMaleCommander(Player main)
        {
            if (main == null || owner == null) return false;
            string cid = owner.AudioChoice(main)?.Character?.id ?? "";
            return string.Equals(cid, DollAffinityStore.CommanderCharId, StringComparison.Ordinal);
        }

        private List<(string Cid, Player Actor, float Score)> CollectNearbyStandingDolls(GameWorld world, Player main, float maxDistMeters,
            string requiredProfile = null, int targetSeatMask = 0, bool requireVoice = false)
        {
            var result = new List<(string Cid, Player Actor, float Score)>(4);
            if (world?.RegisteredPlayers == null || main == null || owner == null) return result;
            float maxSq = maxDistMeters * maxDistMeters;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < world.RegisteredPlayers.Count; i++)
            {
                var p = Gfl2Cast.As<Player>(world.RegisteredPlayers[i]);
                if (p == null || Gfl2Ref.Same(p, main)) continue;
                // Filter by actual assignee before deduplicating two copies of the same doll.
                if (requiredProfile != null && !string.Equals(p.ProfileId, requiredProfile, StringComparison.Ordinal)) continue;
                if (targetSeatMask != 0 && (!EchelonRuntime.TryGetMember(p.ProfileId, out var member) ||
                    member == null || (targetSeatMask & (1 << (member.Seat - 1))) == 0)) continue;
                if (requireVoice && !CanRelay(p)) continue;
                var hc = p.HealthController;
                if (hc == null || !hc.IsAlive) continue;
                if (CharacterAudio.IsPlayerDowned(p)) continue;
                if (!SquadVoiceFilter50.IsCompanion(owner, main, p)) continue;

                float dSq = (p.Position - main.Position).sqrMagnitude;
                if (dSq > maxSq) continue;

                string cid = owner.AudioChoice(p)?.Character?.id ?? "";
                if (!DollAffinityStore.IsPlayableDollId(cid) || !seen.Add(cid)) continue;

                // Softly penalize whoever just spoke as Primary so all squadmates naturally rotate!
                float score = dSq + (string.Equals(cid, lastPrimaryResponderCid, StringComparison.Ordinal) ? 450f : 0f);
                result.Add((cid, p, score));
            }
            result.Sort((a, b) => a.Score.CompareTo(b.Score));
            return result;
        }

        private string TryPickDollCommandReplyWav(string dollCid, string slotKey, bool requireNoCommanderAddress = false)
        {
            if (manifest?.doll_command_replies == null || string.IsNullOrEmpty(dollCid) || string.IsNullOrEmpty(slotKey))
                return null;
            if (!manifest.doll_command_replies.TryGetValue(dollCid, out var slots) || slots == null)
                return null;
            if (!slots.TryGetValue(slotKey, out var pool) || pool == null)
                return null;
            return TryPickDualTierWav(dollCid, "cmd:" + slotKey, pool, requireNoCommanderAddress);
        }

        private string TryPickDollCompanionWav(string dollCid, string slotKey, bool requireNoCommanderAddress = false, VoiceFacts facts = VoiceFacts.None)
        {
            if (manifest?.doll_companion_reactions == null || string.IsNullOrEmpty(dollCid) || string.IsNullOrEmpty(slotKey))
                return null;
            if (!manifest.doll_companion_reactions.TryGetValue(dollCid, out var slots) || slots == null)
                return null;
            if (!slots.TryGetValue(slotKey, out var pool) || pool == null)
                return null;
            return TryPickDualTierWav(dollCid, "comp:" + slotKey, pool, requireNoCommanderAddress, facts);
        }

        internal string TryPickWingmanChimeWav(string dollCid, string category, bool requireNoCommanderAddress = false)
        {
            if (manifest?.doll_wingman_chimes == null || string.IsNullOrEmpty(dollCid) || string.IsNullOrEmpty(category))
                return null;
            if (!manifest.doll_wingman_chimes.TryGetValue(dollCid, out var cats) || cats == null)
                return null;
            return TryPickArrayTake(cats, category, "wing:" + dollCid + ":" + category + (requireNoCommanderAddress ? ":nc" : ""), requireNoCommanderAddress);
        }

        internal void AppendRefitCommandCandidates(
            List<string> target,
            string dollCid,
            string slotKey,
            bool highAffinity,
            bool allowLowFallback,
            bool excludeBattlefieldKeywords,
            bool requireNoCommanderAddress)
        {
            if (target == null || manifest?.doll_command_replies == null || string.IsNullOrEmpty(dollCid) || string.IsNullOrEmpty(slotKey))
                return;
            if (!manifest.doll_command_replies.TryGetValue(dollCid, out var slots) || slots == null)
                return;
            if (!slots.TryGetValue(slotKey, out var pool) || pool == null)
                return;

            void Collect(string[] arr)
            {
                if (arr == null || owner?.Audio == null) return;
                for (int i = 0; i < arr.Length; i++)
                {
                    string w = arr[i];
                    if (string.IsNullOrEmpty(w) || !owner.Audio.HasAudioFile(w)) continue;
                    if (requireNoCommanderAddress && VoiceSubtitleOverlay.MentionsCommanderAddress(w)) continue;
                    if (excludeBattlefieldKeywords && VoiceSubtitleOverlay.ContainsBattlefieldOnlyKeywords(w)) continue;
                    if (!target.Contains(w))
                        target.Add(w);
                }
            }

            int before = target.Count;
            Collect(highAffinity ? pool.high : pool.low);
            if (target.Count == before && highAffinity && allowLowFallback)
                Collect(pool.low);
        }

        private string TryPickDualTierWav(string dollCid, string deckTag, DualTierPool pool, bool requireNoCommanderAddress = false, VoiceFacts facts = VoiceFacts.None)
        {
            if (pool == null) return null;
            bool isHigh = !requireNoCommanderAddress && DollAffinityStore.Instance != null && DollAffinityStore.Instance.IsHighAffinity(dollCid);
            string[] first = isHigh ? pool.high : pool.low;
            // Strict one-way affinity gate: High may fall back to Low, NEVER Low -> High!
            string[] second = isHigh ? pool.low : null;
            string ncSuffix = requireNoCommanderAddress ? ":nc" : "";

            string wav = PickReadyFromArray(first, deckTag + ":" + dollCid + ":" + (isHigh ? "H" : "L") + ncSuffix, requireNoCommanderAddress, facts);
            if (!string.IsNullOrEmpty(wav)) return wav;
            return second != null ? PickReadyFromArray(second, deckTag + ":" + dollCid + ":L" + ncSuffix, requireNoCommanderAddress, facts) : null;
        }

        private string TryPickArrayTake(Dictionary<string, string[]> dict, string key, string deckKey, bool requireNoCommanderAddress = false)
        {
            if (dict == null || string.IsNullOrEmpty(key) || !dict.TryGetValue(key, out var arr) || arr == null || arr.Length == 0)
                return null;
            return PickReadyFromArray(arr, deckKey, requireNoCommanderAddress);
        }

        private string PickReadyFromArray(string[] arr, string deckKey, bool requireNoCommanderAddress = false, VoiceFacts facts = VoiceFacts.None)
        {
            if (arr == null || arr.Length == 0 || owner?.Audio == null) return null;
            var ready = new List<string>(arr.Length);
            for (int i = 0; i < arr.Length; i++)
            {
                string w = arr[i];
                if (string.IsNullOrEmpty(w) || !owner.Audio.HasAudioFile(w)) continue;
                if (!VoiceSceneRules.Eligible(w, facts)) continue;
                if (requireNoCommanderAddress && VoiceSubtitleOverlay.MentionsCommanderAddress(w)) continue;
                ready.Add(w);
            }
            if (ready.Count == 0) return null;
            int idx = NextShuffledIndex(deckKey, ready.Count);
            return ready[idx];
        }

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

        private bool CheckCooldownReady(string key, float now)
        {
            return !cooldowns.TryGetValue(key, out float allowAt) || now >= allowAt;
        }

        private void StampCooldown(string key, float now, float durationSec)
        {
            cooldowns[key] = now + durationSec;
        }
        #endregion

        #region Audition Catalog Integration (`interactions-tactical.json` -> Refitting Room Voice Appreciation)
        private static readonly (string Key, string Cat, string Badge, string Title)[] CmdrCommandAuditionMeta =
        {
            ("Order_FollowHoldFire",   "daily",  "号令·隐蔽", "小队号令 · 随行隐蔽停火"),
            ("Order_MoveToPoint",      "daily",  "号令·机动", "小队号令 · 前往指定战位"),
            ("Order_HoldPosition",     "daily",  "号令·驻守", "小队号令 · 原地警戒驻守"),
            ("Order_EmergencyRegroup", "daily",  "号令·集结", "小队号令 · 紧急回撤重整"),
            ("Order_FollowFire",       "combat", "号令·迎敌", "小队号令 · 随行自由开火"),
            ("Order_PushAssault",      "combat", "号令·强攻", "小队号令 · 全员突击推进")
        };

        private static readonly (string Key, string Cat, string Badge, string Title)[] CmdrReverseAuditionMeta =
        {
            ("Ack_DollReload",        "solo",   "回应·掩护", "随行回应 · 掩护人形换弹"),
            ("Ack_DollHealOrHurt",    "solo",   "回应·关切", "随行回应 · 关切人形负伤包扎"),
            ("Apology_FriendlyFire",  "solo",   "回应·致歉", "随行回应 · 战地擦伤致歉"),
            ("Ack_BagClose",          "solo",   "回应·行囊", "随行回应 · 整理协战背包致谢"),
            ("Praise_DollRescueSave", "rescue", "救主嘉奖", "互救回应 · 嘉奖人形舍身救护")
        };

        private static readonly (string Key, string Cat, string LowBadge, string HighBadge, string Title)[] DollCommandAuditionMeta =
        {
            ("Order_FollowHoldFire",   "daily",  "应答·隐蔽", "铭契·隐蔽", "响应号令 · 随行隐蔽停火"),
            ("Order_MoveToPoint",      "daily",  "应答·机动", "铭契·机动", "响应号令 · 前往指定战位"),
            ("Order_HoldPosition",     "daily",  "应答·驻守", "铭契·驻守", "响应号令 · 原地驻守架枪"),
            ("Order_EmergencyRegroup", "daily",  "应答·集结", "铭契·集结", "响应号令 · 紧急回撤靠拢"),
            ("Cmd_GreetingOrReady",    "daily",  "应答·待命", "铭契·待命", "响应点名 · 整装就绪待命"),
            ("Cmd_CalloutClear",       "daily",  "应答·肃清", "铭契·肃清", "响应通报 · 确认区域安全"),
            ("Cmd_DoorAction",         "daily",  "应答·破门", "铭契·破门", "响应指令 · 协同开门警戒"),
            ("Cmd_GoodWork",           "daily",  "应答·嘉奖", "铭契·嘉奖", "回应称赞 · 默契致意"),
            ("Cmd_ThankYou",           "daily",  "应答·回礼", "铭契·回礼", "回应致谢 · 同伴回礼"),
            ("Cmd_NegativeOrBad",      "daily",  "应答·重整", "铭契·重整", "回应受挫 · 安抚重整态势"),
            ("Order_FollowFire",       "combat", "应答·迎敌", "铭契·迎敌", "响应号令 · 随行自由开火"),
            ("Order_PushAssault",      "combat", "应答·强攻", "铭契·强攻", "响应号令 · 全力突击推进"),
            ("Cmd_CoverMe",            "combat", "应答·掩护", "铭契·掩护", "响应呼叫 · 提供火力掩护"),
            ("Cmd_Covering",           "combat", "应答·推进", "铭契·推进", "响应架枪 · 借火力掩护机动"),
            ("Cmd_CalloutEnemy",       "combat", "应答·索敌", "铭契·索敌", "响应报点 · 锁定敌军方位"),
            ("Cmd_CalloutSniper",      "combat", "应答·防狙", "铭契·防狙", "响应示警 · 规避高处狙击"),
            ("Cmd_NeedHelp",           "combat", "应答·驰援", "铭契·驰援", "响应求援 · 火速驰援解围"),
            ("Cmd_NeedSupply",         "combat", "应答·补给", "铭契·补给", "响应呼叫 · 分摊弹药与医疗"),
            ("Cmd_LootCover",          "loot",   "应答·搜护", "铭契·搜护", "响应搜刮 · 打扫战场警戒掩护")
        };

        private static readonly (string Key, string MapName)[] DollMapBriefingAuditionMeta =
        {
            ("Map_GroundZero",  "中心区"),
            ("Map_Factory",     "工厂"),
            ("Map_Customs",     "海关"),
            ("Map_Woods",       "森林"),
            ("Map_Shoreline",   "海岸线"),
            ("Map_Interchange", "立交桥"),
            ("Map_Reserve",     "储备站"),
            ("Map_Lighthouse",  "灯塔"),
            ("Map_Streets",     "塔科夫街区"),
            ("Map_Labs",        "实验室")
        };

        private static readonly (string Key, string LowBadge, string HighBadge, string Title)[] DollCompanionAuditionMeta =
        {
            ("Bag_Open",             "背包开启", "铭契·开包", "开启随行背包交互"),
            ("Bag_Close",            "背包合拢", "铭契·收包", "合上随行背包致意"),
            ("Idle_LookoutWatch",    "驻足放哨", "铭契·守望", "整理行囊期间警戒守望"),
            ("Protect_Commander",    "护主迎敌", "铭契·护主", "指挥官遇袭舍身反击"),
            ("FriendlyFire_Apology", "误伤体谅", "铭契·体谅", "回应指挥官擦伤致歉"),
            ("Cmdr_Reload",          "随行架枪", "铭契·架枪", "掩护指挥官更换弹匣"),
            ("Cmdr_JamOrEmpty",      "排障急援", "铭契·急援", "指挥官卡壳断弹支援"),
            ("Cmdr_LowMag",          "余弹提醒", "铭契·提醒", "提醒指挥官留意余弹"),
            ("Cmdr_GrenadeThrow",    "投雷跟进", "铭契·跟进", "配合指挥官投雷突击"),
            ("Cmdr_SpotThreat",      "强敌警戒", "铭契·警戒", "响应首领与装甲威胁预警"),
            ("Cmdr_MeleeSwitch",     "拔刀互动", "铭契·白刃", "回应指挥官切换近战武器"),
            ("Cmdr_KillHighlight",   "高光喝彩", "铭契·喝彩", "盛赞连杀与超远精准爆头"),
            ("Cmdr_HurtOrTrauma",    "重伤关切", "铭契·心疼", "指挥官负伤焦急护卫"),
            ("Cmdr_StartHeal",       "包扎守卫", "铭契·看护", "守卫指挥官战地急救"),
            ("Cmdr_ArmorBroken",     "碎甲提醒", "铭契·护甲", "提醒指挥官护甲损毁"),
            ("Cmdr_StatusTired",     "疲惫关怀", "铭契·体贴", "关切脱水透支与失温状态"),
            ("Cmdr_Overweight",      "负重分担", "铭契·分担", "主动分担超重行军物资"),
            ("Cmdr_ClutchSurvival",  "绝境庆幸", "铭契·余生", "濒死幸存劫后余生感言"),
            ("Cmdr_MapBriefing",     "简报接话", "铭契·出征", "回应指挥官战区开局简报"),
            ("Cmdr_WeatherRainFog",  "风雨同行", "铭契·风雨", "暴雨浓雾天气并肩行军"),
            ("Cmdr_NightNvg",        "夜视潜行", "铭契·夜行", "开启夜视仪暗夜同行"),
            ("Cmdr_LootGold",        "出金同喜", "铭契·出金", "庆祝搜获高价值大金物资"),
            ("Cmdr_LootTech",        "军工电子", "铭契·电子", "搜获精密电子元件接话"),
            ("Cmdr_LootMed",         "医疗物资", "铭契·医药", "搜获高阶急救器材接话"),
            ("Cmdr_LootFoodBooze",   "搜获饮食", "铭契·投喂", "搜获零食咖啡与佳酿接话"),
            ("Cmdr_EmptyBox3x",      "空箱安慰", "铭契·哄劝", "安慰连开空箱手气不佳"),
            ("Cmdr_ExfilFinal5s",    "撤离读秒", "铭契·归航", "撤离最后五秒平安归途")
        };

        private static readonly (string Key, string Badge, string Title)[] DollWingmanAuditionMeta =
        {
            ("Assault",  "副手·突击", "双人帮腔 · 突击压制附议"),
            ("Defense",  "副手·驻防", "双人帮腔 · 阵地驻守附议"),
            ("Movement", "副手·机动", "双人帮腔 · 队形机动附议"),
            ("Stealth",  "副手·潜行", "双人帮腔 · 静默潜行附议"),
            ("Cover",    "副手·架枪", "双人帮腔 · 交叉掩护附议"),
            ("QuickAck", "副手·复诵", "双人帮腔 · 简短收到确认")
        };

        internal List<Gfl2InteractionEngine.AuditionSceneInfo> CollectAuditionItems(string charId, string fallbackSpeakerName)
        {
            var list = new List<Gfl2InteractionEngine.AuditionSceneInfo>(160);
            if (manifest == null || string.IsNullOrEmpty(charId) || owner?.Audio == null)
                return list;
            if (charId.StartsWith("gfl2.enemy.", StringComparison.Ordinal))
                return list;

            string spk = VoiceSubtitleOverlay.LookupSpeakerName(charId, fallbackSpeakerName);
            if (string.IsNullOrEmpty(spk))
                spk = fallbackSpeakerName ?? "战术终端";

            void AddClipArray(string cat, string badge, string baseTitle, string[] wavs)
            {
                if (wavs == null || wavs.Length == 0) return;
                for (int i = 0; i < wavs.Length; i++)
                {
                    string wav = wavs[i];
                    if (string.IsNullOrEmpty(wav)) continue;
                    bool ready = owner.Audio.HasAudioFile(wav);
                    string b = wavs.Length > 1 ? (badge + " · " + (i + 1)) : badge;
                    string t = wavs.Length > 1 ? (baseTitle + "（其" + (i + 1) + "）") : baseTitle;
                    list.Add(new Gfl2InteractionEngine.AuditionSceneInfo
                    {
                        Category = cat,
                        Badge = b,
                        Title = t,
                        AudioReady = ready,
                        Turns = new[]
                        {
                            new Gfl2InteractionEngine.AuditionTurnInfo
                            {
                                CharId = charId,
                                SpeakerName = spk,
                                Wav = wav,
                                AudioReady = ready
                            }
                        }
                    });
                }
            }

            void AddDualTier(string cat, string lowBadge, string highBadge, string baseTitle, DualTierPool pool)
            {
                if (pool == null) return;
                if (pool.low != null && pool.low.Length > 0)
                    AddClipArray(cat, lowBadge, baseTitle + "（标准）", pool.low);
                if (pool.high != null && pool.high.Length > 0)
                    AddClipArray(cat, highBadge, baseTitle + "（铭契）", pool.high);
            }

            bool isCmdr = string.Equals(charId, DollAffinityStore.CommanderCharId, StringComparison.Ordinal);
            if (isCmdr)
            {
                if (manifest.cmdr_command_calls != null)
                {
                    var handled = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < CmdrCommandAuditionMeta.Length; i++)
                    {
                        var m = CmdrCommandAuditionMeta[i];
                        handled.Add(m.Key);
                        if (manifest.cmdr_command_calls.TryGetValue(m.Key, out var arr))
                            AddClipArray(m.Cat, m.Badge, m.Title, arr);
                    }
                    foreach (var kv in manifest.cmdr_command_calls)
                        if (handled.Add(kv.Key))
                            AddClipArray("daily", "战术号令", "小队战术指令", kv.Value);
                }

                if (manifest.cmdr_reverse_replies != null)
                {
                    var handled = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < CmdrReverseAuditionMeta.Length; i++)
                    {
                        var m = CmdrReverseAuditionMeta[i];
                        handled.Add(m.Key);
                        if (manifest.cmdr_reverse_replies.TryGetValue(m.Key, out var arr))
                            AddClipArray(m.Cat, m.Badge, m.Title, arr);
                    }
                    foreach (var kv in manifest.cmdr_reverse_replies)
                        if (handled.Add(kv.Key))
                            AddClipArray("solo", "随行回应", "指挥官战术回应", kv.Value);
                }
                return list;
            }

            // 1. Doll Tactical Command Replies (19 slots x low/high)
            if (manifest.doll_command_replies != null &&
                manifest.doll_command_replies.TryGetValue(charId, out var cmdSlots) && cmdSlots != null)
            {
                var handled = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < DollCommandAuditionMeta.Length; i++)
                {
                    var m = DollCommandAuditionMeta[i];
                    handled.Add(m.Key);
                    if (cmdSlots.TryGetValue(m.Key, out var pool))
                        AddDualTier(m.Cat, m.LowBadge, m.HighBadge, m.Title, pool);
                }
                foreach (var kv in cmdSlots)
                    if (handled.Add(kv.Key))
                        AddDualTier("daily", "战术应答", "铭契应答", "响应指挥官指令", kv.Value);
            }

            // 2. Doll Map Briefing Replies (10 EFT raid maps)
            if (manifest.doll_map_briefing_replies != null)
            {
                var handled = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < DollMapBriefingAuditionMeta.Length; i++)
                {
                    var m = DollMapBriefingAuditionMeta[i];
                    handled.Add(m.Key);
                    if (manifest.doll_map_briefing_replies.TryGetValue(m.Key, out var byDoll) &&
                        byDoll != null && byDoll.TryGetValue(charId, out var arr))
                    {
                        AddClipArray("daily", "地图简报", "战区开局接话 · " + m.MapName, arr);
                    }
                }
                foreach (var kv in manifest.doll_map_briefing_replies)
                {
                    if (handled.Add(kv.Key) && kv.Value != null && kv.Value.TryGetValue(charId, out var arr))
                        AddClipArray("daily", "地图简报", "战区开局接话", arr);
                }
            }

            // 3. Doll Living-Companion Reactions (27 slots x low/high -> grouped cleanly under "solo" / 陪伴)
            if (manifest.doll_companion_reactions != null &&
                manifest.doll_companion_reactions.TryGetValue(charId, out var compSlots) && compSlots != null)
            {
                var handled = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < DollCompanionAuditionMeta.Length; i++)
                {
                    var m = DollCompanionAuditionMeta[i];
                    handled.Add(m.Key);
                    if (compSlots.TryGetValue(m.Key, out var pool))
                        AddDualTier("solo", m.LowBadge, m.HighBadge, m.Title, pool);
                }
                foreach (var kv in compSlots)
                    if (handled.Add(kv.Key))
                        AddDualTier("solo", "随行陪伴", "铭契陪伴", "战地随行陪伴互动", kv.Value);
            }

            // 4. Multi-Doll Secondary Wingman Chimes (6 categories -> grouped cleanly under "squad" / 协同)
            if (manifest.doll_wingman_chimes != null &&
                manifest.doll_wingman_chimes.TryGetValue(charId, out var wingSlots) && wingSlots != null)
            {
                var handled = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < DollWingmanAuditionMeta.Length; i++)
                {
                    var m = DollWingmanAuditionMeta[i];
                    handled.Add(m.Key);
                    if (wingSlots.TryGetValue(m.Key, out var arr))
                        AddClipArray("squad", m.Badge, m.Title, arr);
                }
                foreach (var kv in wingSlots)
                    if (handled.Add(kv.Key))
                        AddClipArray("squad", "副手帮腔", "双人战术附议", kv.Value);
            }

            return list;
        }
        #endregion
    }
}
