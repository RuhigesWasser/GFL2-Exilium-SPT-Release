using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Unified Real-Time Facial Expression, 20Hz Emotion-Stratified Lip-Sync, and ±5° Micro Eye-Gaze Engine.
    ///
    /// Covers all 3 raid groups:
    ///   1. Friendly Echelon escort squad (4 seats)
    ///   2. Local Player (auto-active whenever camera leaves 1P head: F4 FreeCam, F6/F8 ThirdPerson,
    ///      Fika coop, or ANY external camera mod like HollywoodCam / SPT-Freecam / BodyCamera!)
    ///   3. Hostile enemies mind-projected into playable GFL2 dolls (38 native enemy packs without
    ///      face-motion.bin skip cleanly at zero cost)
    ///
    /// Zero GC allocations per frame in steady state. Fully pure-managed (SPT 4.1.6 Mono + SPT 5.0 IL2CPP safe).
    /// </summary>
    internal static partial class FacialExpressionEngine
    {
        private sealed class ActorFacialState
        {
            public int BodyId;
            public string ProfileId;
            public string BoundCharId;
            public bool IsLocal;
            public bool IsFriendly;
            public bool IsPortrait;
            public Player CachedPlayer;
            public Camera CachedPortraitCamera;
            public bool PortraitCameraLookedUp;

            // Pain burst impulse (Priority 2)
            public float PainUntil;
            public float PainStrength; // 0.60..1.00

            // Timed mood event from voice / companion scene / kill / grenade / rescue (Priority 5)
            public FacialMood EventMood;
            public int EventPriority;
            public float EventUntil;
            public float EventStrength;

            // Delayed follow-up mood (used for 2-turn FriendlyFire apology arc: Shocked -> RelievedSmile)
            public FacialMood PendingMood;
            public float PendingAt;
            public float PendingDuration;
            public float PendingStrength;

            // Combat focus window (Priority 6)
            public float LastFiredAt = -999f;
            public float CombatUntil = -999f;
            public bool IsLookoutScanning;
            public float LookoutScanUntil = -999f;

            // Active 20Hz PCM lip-sync playback
            public byte[] VoiceEnvelope;
            public float VoiceStartedAt = -999f;
            public float VoiceEndAt = -999f;
            public float VoiceDuration;
            public bool VoiceOwnsMood;
            public float LastVoiceMoodUntil, LastVoiceGazeUntil;
            public LipEmotionKind VoiceLipKind = LipEmotionKind.Neutral;
            public float SmoothedLipOpen;

            // Eye gaze tracking & transition blink state
            public float GazeAtCommanderUntil = -999f;
            public bool WasGazingAtTarget;
            public float SmoothedEyeYawDeg;
            public float SmoothedEyePitchDeg;
            public float TransitionBlinkStartedAt = -999f;
            public float TransitionBlinkDuration = 0.115f;
            public float LastTransitionBlinkAt = -999f;

            // Smoothed per-slot weights (length FacialSlot.Count, zero allocations after first bind)
            public readonly float[] SlotCur = new float[FacialChannelMap.SlotCount];
            public float SmoothedSuppressSmile;
            public FacialMood LastResolvedMood = FacialMood.Neutral;
            public float LastMoodWeight;
            public float LastEvalUnscaledTime = -1f;
            public float LastGazeEvalTime = -1f;
            public int LastTouchedFrame;

            // Per-actor blink phase offset so 4 squadmates never blink in robotic unison
            public float BlinkPhaseOffset;
            public RaidPerformance Performance;
            public RaidPerformance Raid => Performance ?? (Performance = new RaidPerformance(BodyId));
        }

        private static readonly Dictionary<int, ActorFacialState> StatesByBody = new Dictionary<int, ActorFacialState>(32);
        private static readonly Dictionary<string, int> ProfileToBody = new Dictionary<string, int>(32, StringComparer.Ordinal);
        private static readonly List<int> StaleBodyKeys = new List<int>(16);

        private static GameWorld trackedWorld;
        private static float nextPruneAt;
        private static int nearestAuditionEscortBodyId;
        private static float nextAuditionScanAt;

        // Reusable scratch buffer for BlendShape weight composition (single-threaded Camera.onPreCull -> zero GC!)
        private static float[] composedWeightsScratch = new float[64];

        // ===================== LIFECYCLE =====================
        internal static void Reset()
        {
            CommanderEvent.Clear();
            foreach (var item in StatesByBody.Values) item.Performance?.UnbindCharacter();
            StatesByBody.Clear();
            ProfileToBody.Clear();
            StaleBodyKeys.Clear();
            trackedWorld = null;
            nearestAuditionEscortBodyId = 0;
            LoungeFacialExperiment.Reset();
        }

        internal static void Tick()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (!Gfl2Ref.Same(world, trackedWorld))
            {
                // Clean slate on entering/leaving raids without touching Portrait states unnecessarily
                trackedWorld = world;
                CommanderEvent.Clear();
                StaleBodyKeys.Clear();
                foreach (var kv in StatesByBody)
                {
                    if (!kv.Value.IsPortrait)
                        StaleBodyKeys.Add(kv.Key);
                }
                for (int i = 0; i < StaleBodyKeys.Count; i++)
                {
                    RetireBody(StaleBodyKeys[i]);
                }
                nearestAuditionEscortBodyId = 0;
            }

            float now = Time.unscaledTime;
            CommanderEvent.Tick(world, now);
            if (!FacialConfig.PersonalRaidFaces)
            {
                foreach (var item in StatesByBody.Values) item.Performance?.UnbindCharacter();
            }
            if (now >= nextPruneAt)
            {
                nextPruneAt = now + 8.0f;
                int curFrame = Time.frameCount;
                StaleBodyKeys.Clear();
                foreach (var kv in StatesByBody)
                {
                    if (curFrame - kv.Value.LastTouchedFrame > 1800 && now > kv.Value.EventUntil && now > kv.Value.VoiceEndAt)
                        StaleBodyKeys.Add(kv.Key);
                }
                for (int i = 0; i < StaleBodyKeys.Count; i++)
                {
                    RetireBody(StaleBodyKeys[i]);
                }
            }

            // Refresh nearest escort bodyId when F12 Audition targets NearestEscort
            if (FacialConfig.AuditionEnabled &&
                FacialConfig.AuditionTarget == FacialAuditionTarget.NearestEscort &&
                now >= nextAuditionScanAt)
            {
                nextAuditionScanAt = now + 0.35f;
                nearestAuditionEscortBodyId = FindNearestEscortBodyId(world);
            }
        }

        private static int FindNearestEscortBodyId(GameWorld world)
        {
            var main = world?.MainPlayer;
            if (main == null) return 0;
            var members = EchelonRuntime.ActiveMembers;
            float bestSq = float.MaxValue;
            int bestId = 0;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m?.Player?.PlayerBody == null || !m.IsAlive) continue;
                float dSq = (m.Player.Position - main.Position).sqrMagnitude;
                if (dSq < bestSq)
                {
                    bestSq = dSq;
                    bestId = m.Player.PlayerBody.GetInstanceID();
                }
            }
            return bestId;
        }

        private static void RetireBody(int bodyId)
        {
            if (!StatesByBody.TryGetValue(bodyId, out var state)) return;
            // Another body may already own the same profile after a respawn.
            if (!string.IsNullOrEmpty(state.ProfileId) &&
                ProfileToBody.TryGetValue(state.ProfileId, out int mapped) && mapped == bodyId)
                ProfileToBody.Remove(state.ProfileId);
            ReleaseRaidFace(bodyId);
            StatesByBody.Remove(bodyId);
        }

        private static ActorFacialState GetOrCreateState(int bodyId, string profileId = null)
        {
            if (bodyId == 0) return null;
            StatesByBody.TryGetValue(bodyId, out var st);
            if (st != null && !string.IsNullOrEmpty(profileId) && !string.IsNullOrEmpty(st.ProfileId) &&
                !string.Equals(st.ProfileId, profileId, StringComparison.Ordinal))
            {
                // Recycled body IDs must not inherit speech, gaze or injury from the old player.
                RetireBody(bodyId);
                st = null;
            }
            if (st == null)
            {
                st = new ActorFacialState
                {
                    BodyId = bodyId,
                    BlinkPhaseOffset = (Mathf.Abs(bodyId * 0.6180339f) % 1f) * 3.7f
                };
                StatesByBody[bodyId] = st;
            }
            if (!string.IsNullOrEmpty(profileId) && string.IsNullOrEmpty(st.ProfileId))
            {
                st.ProfileId = profileId;
                ProfileToBody[profileId] = bodyId;
            }
            return st;
        }

        private static ActorFacialState GetOrCreateForPlayer(Player player)
        {
            if (player == null || player.PlayerBody == null) return null;
            int bodyId = player.PlayerBody.GetInstanceID();
            var st = GetOrCreateState(bodyId, player.ProfileId);
            if (st != null)
            {
                st.CachedPlayer = player;
                st.IsLocal = player.IsYourPlayer;
            }
            return st;
        }

        private static bool TryGetByProfile(string profileId, out ActorFacialState state)
        {
            state = null;
            if (string.IsNullOrEmpty(profileId)) return false;
            if (ProfileToBody.TryGetValue(profileId, out int bid) && StatesByBody.TryGetValue(bid, out state))
                return true;
            return false;
        }

        internal static bool TryGetActorSnapshot(int bodyId, out FacialActorSnapshot snapshot)
        {
            snapshot = default;
            if (!StatesByBody.TryGetValue(bodyId, out var st))
                return false;
            float now = Time.unscaledTime;
            snapshot = new FacialActorSnapshot
            {
                Mood = st.LastResolvedMood,
                MoodWeight = st.LastMoodWeight,
                LipOpen01 = st.SmoothedLipOpen,
                IsSpeaking = now >= st.VoiceStartedAt && now < st.VoiceEndAt,
                IsEyeGazeActive = st.WasGazingAtTarget
            };
            return true;
        }

        // ===================== EVENT BUS INGESTION =====================
        private static void PushTimedMood(ActorFacialState st, FacialMood mood, float durationSec, int priority, float strength = 1.0f)
        {
            if (st == null || durationSec <= 0.05f) return;
            float now = Time.unscaledTime;
            if (now < st.EventUntil && priority < st.EventPriority)
                return;
            st.EventMood = mood;
            st.EventPriority = priority;
            st.VoiceOwnsMood = false;
            st.EventUntil = now + durationSec;
            st.EventStrength = Mathf.Clamp(strength, 0.35f, 1.15f);
        }

        private static void TriggerTransitionBlink(ActorFacialState st, float now)
        {
            if (st == null) return;
            if (now - st.LastTransitionBlinkAt < 0.70f) return;
            st.TransitionBlinkStartedAt = now;
            st.TransitionBlinkDuration = 0.11f;
            st.LastTransitionBlinkAt = now;
        }

        private static bool IsHighAffinityDoll(string charId)
        {
            return !string.IsNullOrEmpty(charId) &&
                   DollAffinityStore.IsPlayableDollId(charId) &&
                   DollAffinityStore.Instance != null &&
                   DollAffinityStore.Instance.IsHighAffinity(charId);
        }

        internal static void NotifyWeaponFired(int bodyId)
        {
            if (!FacialConfig.Enabled || bodyId == 0) return;
            var st = GetOrCreateState(bodyId);
            if (st == null) return;
            float now = Time.unscaledTime;
            if (FacialConfig.RaidPerformance) st.Raid.Fired(now);
            st.LastFiredAt = now;
            st.CombatUntil = Mathf.Max(st.CombatUntil, now + 2.6f);
        }

        internal static void NotifyActorDamaged(Player victim, float damage, EDamageType damageType, IPlayer attacker)
        {
            if (!FacialConfig.Enabled || victim == null || victim.PlayerBody == null) return;
            var hc = victim.HealthController;
            if (hc != null && !hc.IsAlive) return;

            var st = GetOrCreateForPlayer(victim);
            if (st == null) return;

            float dmg = Mathf.Max(0f, damage);
            bool isExplosion = damageType == EDamageType.Explosion ||
                               damageType == EDamageType.GrenadeFragment ||
                               damageType == EDamageType.Landmine;

            // Ignore micro zero-damage scratches unless genuine hit or explosion
            if (dmg < 1.0f && !isExplosion && attacker == null)
                return;

            float now = Time.unscaledTime;
            bool heavy = isExplosion || dmg >= 28f;
            float dur = heavy ? 1.10f : (dmg >= 10f ? 0.78f : 0.55f);
            float strength = heavy ? 1.05f : (dmg >= 10f ? 0.90f : 0.76f);
            if (FacialConfig.RaidPerformance)
            {
                st.Raid.Hit(now, strength, isExplosion);
                if (now >= st.PainUntil) st.PainStrength = 0f;
            }

            st.PainUntil = Mathf.Max(st.PainUntil, now + dur);
            st.PainStrength = Mathf.Max(st.PainStrength, strength);
            st.CombatUntil = Mathf.Max(st.CombatUntil, now + 4.5f);

            // Friendly fire from local player onto escort -> brief ShockedHurt after initial pain flinch!
            var gw = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            var main = gw?.MainPlayer;
            if (main != null && !Gfl2Ref.Same(victim, main) &&
                attacker != null &&
                attacker.ProfileId == main.ProfileId &&
                DestroyerAppearance.Instance != null &&
                DestroyerAppearance.Instance.IsFriendlyActor(victim.ProfileId, victim.PlayerBody?.Equipment?.Id.ToString(), victim))
            {
                if (FacialConfig.PersonalRaidFaces) st.Raid.FriendlyHit(now);
                PushTimedMood(st, FacialMood.ShockedHurt, 2.1f, priority: 6, strength: 0.92f);
                st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 2.6f);
            }
        }

        internal static void NotifyLocalPlayerDamaged(Player main, float actualLoss, float commonNorm, bool newlyDestroyedPart, bool nowDowned)
        {
            if (!FacialConfig.Enabled || main == null) return;
            float now = Time.unscaledTime;
            var st = GetOrCreateForPlayer(main);
            if (st != null)
            {
                bool severe = nowDowned || newlyDestroyedPart || actualLoss >= 32f || commonNorm <= 0.45f;
                if (FacialConfig.RaidPerformance)
                {
                    st.Raid.Hit(now, severe ? 1.05f : .82f, false);
                    if (now >= st.PainUntil) st.PainStrength = 0f;
                }
                st.PainUntil = Mathf.Max(st.PainUntil, now + (severe ? 1.15f : 0.70f));
                st.PainStrength = Mathf.Max(st.PainStrength, severe ? 1.05f : 0.82f);
                st.CombatUntil = Mathf.Max(st.CombatUntil, now + 5.0f);
            }

            // Nearby standing escort dolls react with anxious worry when Commander takes a heavy blow!
            if (actualLoss >= 18f || newlyDestroyedPart || nowDowned || commonNorm <= 0.48f)
            {
                var members = EchelonRuntime.ActiveMembers;
                for (int i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    if (m?.Player == null || !m.IsAlive || m.IsDowned) continue;
                    if ((m.Player.Position - main.Position).sqrMagnitude > 22f * 22f) continue;
                    var est = GetOrCreateForPlayer(m.Player);
                    if (est == null) continue;
                    if (FacialConfig.PersonalRaidFaces) est.Raid.Alarm(now, true, nowDowned);
                    PushTimedMood(est, FacialMood.AnxiousWorried, nowDowned ? 5.0f : 3.2f, priority: 6, strength: nowDowned ? 1.0f : 0.88f);
                    est.GazeAtCommanderUntil = Mathf.Max(est.GazeAtCommanderUntil, now + 2.6f);
                }
            }
        }

        internal static void NotifyActorDowned(Player victim)
        {
            if (!FacialConfig.Enabled || victim == null) return;
            float now = Time.unscaledTime;
            if (victim.IsYourPlayer) CommanderEvent.Start(victim, now);
            var vst = GetOrCreateForPlayer(victim);
            if (vst != null)
            {
                vst.PainUntil = Mathf.Max(vst.PainUntil, now + 1.25f);
                vst.PainStrength = 1.05f;
                if (FacialConfig.RaidPerformance) vst.Raid.Hit(now, 1.05f, false);
            }

            // Alert all standing nearby escorts (Commander downed -> intense anxious rush!)
            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m?.Player == null || Gfl2Ref.Same(m.Player, victim) || !m.IsAlive || m.IsDowned) continue;
                if ((m.Player.Position - victim.Position).sqrMagnitude > 30f * 30f) continue;
                var est = GetOrCreateForPlayer(m.Player);
                if (est == null) continue;
                if (FacialConfig.PersonalRaidFaces)
                {
                    est.Raid.Alarm(now, victim.IsYourPlayer, true);
                    if (!victim.IsYourPlayer) est.Raid.Witness(m.Player, victim, now);
                }
                PushTimedMood(est, FacialMood.AnxiousWorried, victim.IsYourPlayer ? 6.5f : 4.2f, priority: 7, strength: 1.0f);
                if (victim.IsYourPlayer)
                    est.GazeAtCommanderUntil = Mathf.Max(est.GazeAtCommanderUntil, now + 4.5f);
            }
        }

        internal static void NotifyActorRevived(Player patient, Player rescuer)
        {
            if (!FacialConfig.Enabled) return;
            float now = Time.unscaledTime;
            if (patient != null)
            {
                CommanderEvent.Recover(patient, rescuer, now);
                if (!patient.IsYourPlayer && patient.PlayerBody != null)
                {
                    int who = patient.PlayerBody.GetInstanceID();
                    foreach (var s in StatesByBody.Values) s.Performance?.RecoveredAlly(who, now);
                }
                var pst = GetOrCreateForPlayer(patient);
                if (pst != null)
                {
                    pst.PainUntil = 0f;
                if (FacialConfig.RaidPerformance) { pst.EventUntil = 0f; pst.Raid.Revived(now, true); }
                    bool hi = IsHighAffinityDoll(pst.BoundCharId);
                    PushTimedMood(pst, hi ? FacialMood.AffectionWarm : FacialMood.FriendlySmile, 4.2f, priority: 6, strength: 0.95f);
                    pst.GazeAtCommanderUntil = Mathf.Max(pst.GazeAtCommanderUntil, now + 3.2f);
                }
            }
            if (rescuer != null)
            {
                var rst = GetOrCreateForPlayer(rescuer);
                if (rst != null)
                {
                if (FacialConfig.RaidPerformance) { rst.EventUntil = 0f; rst.Raid.Revived(now, false); }
                bool hi = IsHighAffinityDoll(rst.BoundCharId);
                    PushTimedMood(rst, hi ? FacialMood.AffectionWarm : FacialMood.WarmConcern, 3.8f, priority: 6, strength: 0.92f);
                    rst.GazeAtCommanderUntil = Mathf.Max(rst.GazeAtCommanderUntil, now + 2.8f);
                }
            }
        }

        internal static void NotifyCompanionScene(Player actor, string sceneLabel, string charId)
        {
            if (!FacialConfig.Enabled || actor == null || string.IsNullOrEmpty(sceneLabel)) return;
            var st = GetOrCreateForPlayer(actor);
            if (st == null) return;
            if (!string.IsNullOrEmpty(charId)) st.BoundCharId = charId;

            float now = Time.unscaledTime;
            bool hi = IsHighAffinityDoll(st.BoundCharId);

            // Normalize prefixes ("Companion:", "Tactical:Reply:", "Tactical:Wingman:", "CommanderReply:")
            string key = sceneLabel;
            int lastColon = key.LastIndexOf(':');
            if (lastColon >= 0 && lastColon + 1 < key.Length)
                key = key.Substring(lastColon + 1);
            if (FacialConfig.RaidPerformance)
                st.Raid.Scene(key, now, st);

            switch (key)
            {
                case "Bag_Open":
                    PushTimedMood(st, hi ? FacialMood.AffectionWarm : FacialMood.FriendlySmile, 3.8f, priority: 6, strength: 0.95f);
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 3.2f);
                    break;
                case "Bag_Close":
                    PushTimedMood(st, hi ? FacialMood.AffectionWarm : FacialMood.FriendlySmile, 2.2f, priority: 5, strength: 0.85f);
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 1.4f);
                    break;
                case "LookoutWatch":
                case "Idle_LookoutWatch":
                    PushTimedMood(st, FacialMood.AlertTense, 4.0f, priority: 4, strength: 0.82f);
                    st.IsLookoutScanning = true;
                    st.LookoutScanUntil = now + 5.5f;
                    break;
                case "Protect_Commander":
                    PushTimedMood(st, FacialMood.FierceProtect, 3.8f, priority: 7, strength: 1.0f);
                    st.CombatUntil = Mathf.Max(st.CombatUntil, now + 4.5f);
                    break;
                case "FriendlyFire_Apology":
                    // 2-turn emotional arc: doll forgiving Commander shifts smoothly to warm relief!
                    PushTimedMood(st, FacialMood.WarmConcern, 3.4f, priority: 7, strength: 0.92f);
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 3.0f);
                    break;
                case "Apology_FriendlyFire":
                    // Male Commander apologizing -> sober concerned expression
                    PushTimedMood(st, FacialMood.WarmConcern, 2.8f, priority: 6, strength: 0.90f);
                    break;
                case "Cmdr_LootGold":
                case "Cmdr_KillHighlight":
                case "Cmdr_ExfilFinal5s":
                case "Cmdr_ClutchSurvival":
                    PushTimedMood(st, FacialMood.Cheerful, 3.6f, priority: 5, strength: 0.95f);
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 2.2f);
                    break;
                case "Cmdr_LootTech":
                case "Cmdr_LootMed":
                case "Cmdr_LootFoodBooze":
                case "Cmd_GoodWork":
                case "Cmd_ThankYou":
                case "Cmd_GreetingOrReady":
                case "Cmd_CalloutClear":
                case "Ack_BagClose":
                case "Praise_DollRescueSave":
                    PushTimedMood(st, hi ? FacialMood.AffectionWarm : FacialMood.FriendlySmile, 3.0f, priority: 5, strength: 0.90f);
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 2.0f);
                    break;
                case "Cmdr_EmptyBox3x":
                case "Cmdr_StatusTired":
                case "Cmdr_Overweight":
                case "Cmd_NegativeOrBad":
                case "Ack_DollHealOrHurt":
                    PushTimedMood(st, FacialMood.WarmConcern, 3.2f, priority: 5, strength: 0.88f);
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 2.0f);
                    break;
                case "Cmdr_HurtOrTrauma":
                case "Cmdr_StartHeal":
                case "Cmdr_ArmorBroken":
                    PushTimedMood(st, FacialMood.AnxiousWorried, 3.6f, priority: 6, strength: 0.95f);
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 2.4f);
                    break;
                case "Order_PushAssault":
                case "Order_FollowFire":
                case "Cmd_CalloutEnemy":
                case "Cmd_CoverMe":
                case "Assault":
                case "Cover":
                case "Cmdr_GrenadeThrow":
                case "Cmdr_MeleeSwitch":
                    PushTimedMood(st, FacialMood.CombatFocus, 3.2f, priority: 5, strength: 0.95f);
                    st.CombatUntil = Mathf.Max(st.CombatUntil, now + 3.5f);
                    break;
                case "Order_FollowHoldFire":
                case "Order_HoldPosition":
                case "Order_MoveToPoint":
                case "Order_EmergencyRegroup":
                case "Cmd_CalloutSniper":
                case "Cmd_NeedHelp":
                case "Cmd_NeedSupply":
                case "Cmd_DoorAction":
                case "Cmd_LootCover":
                case "Cmdr_Reload":
                case "Cmdr_JamOrEmpty":
                case "Cmdr_LowMag":
                case "Cmdr_SpotThreat":
                case "Cmdr_WeatherRainFog":
                case "Cmdr_NightNvg":
                case "Cmdr_MapBriefing":
                case "Stealth":
                case "Defense":
                case "Movement":
                    PushTimedMood(st, FacialMood.AlertTense, 2.8f, priority: 4, strength: 0.85f);
                    break;
            }
        }

        internal static void NotifyReloadOrMalfunction(Player actor, bool isMalfunction)
        {
            if (!FacialConfig.Enabled || actor == null) return;
            var st = GetOrCreateForPlayer(actor);
            if (st == null) return;
            if (FacialConfig.RaidPerformance) st.Raid.WeaponTask(Time.unscaledTime, isMalfunction);
            if (isMalfunction)
                PushTimedMood(st, FacialMood.ShockedHurt, 1.8f, priority: 5, strength: 0.82f);
            else
                PushTimedMood(st, FacialMood.AlertTense, 2.2f, priority: 4, strength: 0.78f);
        }

        internal static void NotifyEnemyKilled(Player killer, bool isFriendlyKiller)
        {
            if (!FacialConfig.Enabled || killer == null) return;
            var st = GetOrCreateForPlayer(killer);
            if (st == null) return;
            if (isFriendlyKiller)
                PushTimedMood(st, FacialMood.CombatFocus, 2.0f, priority: 4, strength: 0.88f);
        }

        internal static void NotifyExfilReached(Player main)
        {
            if (!FacialConfig.Enabled || main == null) return;
            float now = Time.unscaledTime;
            var mst = GetOrCreateForPlayer(main);
            if (mst != null)
            {
                if (FacialConfig.PersonalRaidFaces) mst.Raid.Evacuated(now);
                PushTimedMood(mst, FacialMood.FriendlySmile, 4.5f, priority: 5, strength: 0.90f);
            }

            var members = EchelonRuntime.ActiveMembers;
            for (int i = 0; i < members.Count; i++)
            {
                var m = members[i];
                if (m?.Player == null || !m.IsAlive || m.IsDowned) continue;
                var est = GetOrCreateForPlayer(m.Player);
                if (est == null) continue;
                bool hi = IsHighAffinityDoll(est.BoundCharId);
                if (FacialConfig.PersonalRaidFaces) est.Raid.Evacuated(now);
                PushTimedMood(est, hi ? FacialMood.AffectionWarm : FacialMood.Cheerful, 5.0f, priority: 5, strength: 0.95f);
                est.GazeAtCommanderUntil = Mathf.Max(est.GazeAtCommanderUntil, now + 3.0f);
            }
        }

        /// <summary>
        /// Central voice playback ingestion called from <see cref="CharacterAudio.MapVoice"/>
        /// right as any custom GFL2 voice line begins playing. Drives BOTH 20Hz PCM lip-sync AND contextual mood!
        /// </summary>
        internal static void NotifyVoicePlayed(
            Player speakerPlayer,
            WardrobeChoice choice,
            EPhraseTrigger displayTrigger,
            string effectiveKey,
            string selectedRelPath,
            float clipLength,
            bool isLocal,
            bool isFriendly)
        {
            if (!FacialConfig.Enabled || speakerPlayer == null || speakerPlayer.PlayerBody == null) return;
            if (displayTrigger == EPhraseTrigger.OnBreath) return;
            if (displayTrigger == EPhraseTrigger.OnDeath)
            {
                // MapVoice already emitted this actor's death caption, including non-local allies.
                NotifyVoiceStopped(speakerPlayer, clearCaption: false);
                return;
            }
            if (clipLength <= 0.05f) return;

            var st = GetOrCreateForPlayer(speakerPlayer);
            if (st == null) return;
            st.IsLocal = isLocal;
            st.IsFriendly = isFriendly;
            if (choice?.Character?.id != null)
                st.BoundCharId = choice.Character.id;

            float now = Time.unscaledTime;
            bool sync = FacialConfig.SpokenRaidFaces && (isLocal || isFriendly) &&
                Rendering.RaidWorldReady.IsBattleRaid && !st.IsPortrait;
            if (sync && st.Performance != null && (st.VoiceEndAt > now || st.VoiceOwnsMood))
                st.Performance.StopSpeech(st, now);
            float dur = Mathf.Clamp(clipLength, sync ? .06f : .25f, 18.0f);

            // Bind 20Hz PCM envelope for rock-solid lip-sync regardless of distance or BetterAudio pooling!
            FacialLipSyncEnvelope.TryGet(selectedRelPath, out byte[] env);
            st.VoiceEnvelope = env;
            st.VoiceStartedAt = now;
            st.VoiceDuration = dur;
            st.VoiceEndAt = now + dur;

            // Map trigger/effectiveKey into emotion & lip-sync family
            bool hi = isFriendly && IsHighAffinityDoll(st.BoundCharId);
            ClassifyVoiceTrigger(displayTrigger, effectiveKey, hi, isFriendly,
                out FacialMood voiceMood, out LipEmotionKind lipKind, out int prio, out bool glanceCmdr);

            if (FacialConfig.RaidPerformance)
            {
                st.Raid.articulation = FacialLipSyncEnvelope.Articulation(selectedRelPath);
                st.Raid.Voice(st, effectiveKey, selectedRelPath, displayTrigger, hi, now, ref voiceMood, ref lipKind, ref prio, ref glanceCmdr);
                if (isLocal || isFriendly) NotifyRaidListeners(st, speakerPlayer, now, dur);
            }

            st.VoiceLipKind = lipKind;
            if (voiceMood != FacialMood.Neutral)
            {
                float cap = FacialConfig.RaidPerformance ? 18.45f : 6f;
                float moodTime = Mathf.Clamp(dur + .45f, 1.4f, cap);
                PushTimedMood(st, voiceMood, moodTime, prio, .92f);
                if (sync && st.EventUntil == now + moodTime && st.EventPriority == prio && st.EventMood == voiceMood)
                {
                    st.VoiceOwnsMood = true;
                    st.LastVoiceMoodUntil = st.EventUntil;
                }
            }

            if (glanceCmdr && isFriendly && !isLocal)
            {
                float until = now + Mathf.Min(dur + .4f, 3.2f);
                if (until > st.GazeAtCommanderUntil)
                {
                    st.GazeAtCommanderUntil = until;
                    if (sync) st.LastVoiceGazeUntil = until;
                }
            }
        }

        private static void ClassifyVoiceTrigger(
            EPhraseTrigger trigger,
            string effKey,
            bool highAff,
            bool isFriendly,
            out FacialMood mood,
            out LipEmotionKind lip,
            out int priority,
            out bool glanceCmdr)
        {
            mood = FacialMood.Neutral;
            lip = LipEmotionKind.Neutral;
            priority = 4;
            glanceCmdr = false;

            string key = effKey ?? "";

            // Check SquadInteractiveDirector scene labels first
            if (key.StartsWith("Companion:", StringComparison.Ordinal) ||
                key.StartsWith("Tactical:", StringComparison.Ordinal) ||
                key.StartsWith("CommanderReply:", StringComparison.Ordinal))
            {
                if (key.IndexOf("Protect", StringComparison.OrdinalIgnoreCase) >= 0)
                { mood = FacialMood.FierceProtect; lip = LipEmotionKind.Angry; priority = 7; return; }
                if (key.IndexOf("Bag_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("GoodWork", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("ThankYou", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("Greeting", StringComparison.OrdinalIgnoreCase) >= 0)
                { mood = highAff ? FacialMood.AffectionWarm : FacialMood.FriendlySmile; lip = LipEmotionKind.Happy; priority = 5; glanceCmdr = true; return; }
                if (key.IndexOf("LootGold", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("KillHighlight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("Exfil", StringComparison.OrdinalIgnoreCase) >= 0)
                { mood = FacialMood.Cheerful; lip = LipEmotionKind.Happy; priority = 5; glanceCmdr = true; return; }
                if (key.IndexOf("Hurt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("Heal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("ArmorBroken", StringComparison.OrdinalIgnoreCase) >= 0)
                { mood = FacialMood.AnxiousWorried; lip = LipEmotionKind.Sad; priority = 6; glanceCmdr = true; return; }
                if (key.IndexOf("Apology", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("EmptyBox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("Tired", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("Overweight", StringComparison.OrdinalIgnoreCase) >= 0)
                { mood = FacialMood.WarmConcern; lip = LipEmotionKind.Neutral; priority = 5; glanceCmdr = true; return; }
                if (key.IndexOf("Assault", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("Fire", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    key.IndexOf("Enemy", StringComparison.OrdinalIgnoreCase) >= 0)
                { mood = FacialMood.CombatFocus; lip = LipEmotionKind.Tense; priority = 5; return; }
            }

            // Pain / Injury / Agony
            if (trigger == EPhraseTrigger.OnAgony || trigger == EPhraseTrigger.HurtNearDeath ||
                trigger == EPhraseTrigger.HurtHeavy || trigger == EPhraseTrigger.HurtMedium ||
                trigger == EPhraseTrigger.HurtLight || trigger == EPhraseTrigger.OnBeingHurt ||
                key.IndexOf("Hurt", StringComparison.Ordinal) >= 0 ||
                key.IndexOf("Bleed", StringComparison.Ordinal) >= 0 ||
                key.IndexOf("Broken", StringComparison.Ordinal) >= 0)
            {
                mood = (trigger == EPhraseTrigger.HurtNearDeath || trigger == EPhraseTrigger.OnAgony)
                    ? FacialMood.WeakExhausted
                    : FacialMood.PainBurst;
                lip = LipEmotionKind.Pain;
                priority = 6;
                return;
            }

            // Friendly Fire / Grenade Danger / Jam
            if (trigger == EPhraseTrigger.FriendlyFire || trigger == EPhraseTrigger.OnEnemyGrenade ||
                trigger == EPhraseTrigger.OnWeaponJammed || trigger == EPhraseTrigger.OnWeaponMisfired)
            {
                mood = FacialMood.ShockedHurt;
                lip = LipEmotionKind.Pain;
                priority = 6;
                glanceCmdr = trigger == EPhraseTrigger.FriendlyFire;
                return;
            }

            // Rescue / Friendly Down / Need Help
            if (trigger == EPhraseTrigger.OnFriendlyDown || trigger == EPhraseTrigger.NeedHelp ||
                key == "Mandown" || key == "Alone" || key.IndexOf("Rescue", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                mood = FacialMood.AnxiousWorried;
                lip = LipEmotionKind.Sad;
                priority = 6;
                glanceCmdr = true;
                return;
            }

            // Furious Shout / Provocation / TeamKill Vengeance / Melee
            if (trigger == EPhraseTrigger.Provocation || trigger == EPhraseTrigger.Toxic ||
                trigger == EPhraseTrigger.Mooing || key == "TeamKill" ||
                trigger == EPhraseTrigger.KnifesOnly || trigger == EPhraseTrigger.LowKarmaAttack)
            {
                mood = isFriendly ? FacialMood.FierceProtect : FacialMood.AngryFierce;
                lip = LipEmotionKind.Angry;
                priority = 6;
                return;
            }

            // Combat Engagement / Contact / Suppression / Grenade Throw
            if (trigger == EPhraseTrigger.OnFight || trigger == EPhraseTrigger.OnFirstContact ||
                trigger == EPhraseTrigger.OnRepeatedContact || trigger == EPhraseTrigger.Fire ||
                trigger == EPhraseTrigger.Suppress || trigger == EPhraseTrigger.Gogogo ||
                trigger == EPhraseTrigger.OnGrenade || trigger == EPhraseTrigger.Covering ||
                trigger == EPhraseTrigger.InTheFront || trigger == EPhraseTrigger.LeftFlank ||
                trigger == EPhraseTrigger.RightFlank || trigger == EPhraseTrigger.OnSix ||
                trigger == EPhraseTrigger.UnderFire || trigger == EPhraseTrigger.Scav ||
                key == "Boss" || key == "Cultist" || key == "Btr")
            {
                mood = isFriendly ? FacialMood.CombatFocus : FacialMood.AngryFierce;
                lip = LipEmotionKind.Tense;
                priority = 5;
                return;
            }

            // Alert / Reload / Sniper / Cover / Hold / Silence
            if (trigger == EPhraseTrigger.OnWeaponReload || trigger == EPhraseTrigger.OnOutOfAmmo ||
                trigger == EPhraseTrigger.SniperPhrase || trigger == EPhraseTrigger.Silence ||
                trigger == EPhraseTrigger.HoldFire || trigger == EPhraseTrigger.HoldPosition ||
                trigger == EPhraseTrigger.GetInCover || trigger == EPhraseTrigger.Warning ||
                trigger == EPhraseTrigger.NoisePhrase || trigger == EPhraseTrigger.CoverMe ||
                trigger == EPhraseTrigger.StartHeal)
            {
                mood = FacialMood.AlertTense;
                lip = LipEmotionKind.Tense;
                priority = 4;
                return;
            }

            // Cheerful / Kill Praise / Exfil / Good Loot
            if (trigger == EPhraseTrigger.OnGoodWork || trigger == EPhraseTrigger.GoodWork ||
                trigger == EPhraseTrigger.ExitLocated || key == "LootKey" || key == "LootMoney")
            {
                mood = FacialMood.Cheerful;
                lip = LipEmotionKind.Happy;
                priority = 5;
                glanceCmdr = true;
                return;
            }

            // Friendly Greetings / Thank You / Clear / Ready / Cooperation / EnemyDown
            if (trigger == EPhraseTrigger.Greetings || trigger == EPhraseTrigger.Cooperation ||
                trigger == EPhraseTrigger.Clear || trigger == EPhraseTrigger.Ready ||
                trigger == EPhraseTrigger.Roger || key == "ThankYou")
            {
                mood = highAff ? FacialMood.AffectionWarm : FacialMood.FriendlySmile;
                lip = LipEmotionKind.Happy;
                priority = 4;
                glanceCmdr = trigger == EPhraseTrigger.Greetings || trigger == EPhraseTrigger.Cooperation || key == "ThankYou";
                return;
            }

            if (trigger == EPhraseTrigger.OnEnemyDown || trigger == EPhraseTrigger.EnemyDown ||
                trigger == EPhraseTrigger.ScavDown || key == "KnifeKill")
            {
                mood = isFriendly ? FacialMood.CombatFocus : FacialMood.AngryFierce;
                lip = LipEmotionKind.Tense;
                priority = 5;
                return;
            }
        }

        // ===================== MAIN BLENDSHAPE APPLICATION =====================
        internal static void ApplyToRenderer(
            PresentationMotion motion,
            SkinnedMeshRenderer renderer,
            bool portrait,
            bool presentationActive,
            float animTime,
            float[] lastWeights,
            int bodyId,
            string profileId,
            string boundCharId,
            Player actorPlayer,
            bool isLocal,
            bool isFriendly)
        {
            if (motion == null || renderer == null || lastWeights == null)
                return;

            // Master switch off -> 100% stock PresentationMotion behavior
            if (!FacialConfig.Enabled)
            {
                ReleaseRaidFace(bodyId);
                motion.ApplyFace(renderer, presentationActive, animTime, lastWeights);
                return;
            }

            var map = motion.ChannelMap;
            if (map == null || !map.HasAnyExpressionSlots)
            {
                ReleaseRaidFace(bodyId);
                motion.ApplyFace(renderer, presentationActive, animTime, lastWeights);
                return;
            }

            float now = Time.unscaledTime;
            var st = GetOrCreateState(bodyId, profileId);
            if (st == null)
            {
                motion.ApplyFace(renderer, presentationActive, animTime, lastWeights);
                return;
            }

            st.IsPortrait = portrait;
            st.IsLocal = isLocal;
            st.IsFriendly = isFriendly;
            st.CachedPlayer = actorPlayer;
            if (!string.IsNullOrEmpty(boundCharId)) st.BoundCharId = boundCharId;
            st.LastTouchedFrame = Time.frameCount;

            float dt = st.LastEvalUnscaledTime > 0f
                ? Mathf.Clamp(now - st.LastEvalUnscaledTime, 0.0005f, 0.08f)
                : 0.016f;
            st.LastEvalUnscaledTime = now;

            // --- Step 1: Resolve target mood, intensity, lip-sync open & lip emotion ---
            FacialMood targetMood;
            float moodMul = FacialConfig.Intensity;
            float targetLipOpen = 0f;
            LipEmotionKind lipKind = LipEmotionKind.Neutral;

            bool auditionApplies = DoesAuditionApply(portrait, isLocal, isFriendly, bodyId);
            if (!portrait && !auditionApplies && FacialConfig.RaidPerformance &&
                st.Raid.Render(st, motion, renderer, map, lastWeights, now, dt))
                return;
            if (st.Performance != null) st.Performance.Invalidate();
            if (auditionApplies)
            {
                targetMood = FacialConfig.AuditionMood;
                var audPreset = FacialPresets.Get(map.Archetype, targetMood);
                lipKind = audPreset.LipKind;
                if (FacialConfig.AuditionSimulateLipSync)
                    targetLipOpen = FacialLipSyncEnvelope.Sample(null, now, 99999f);
            }
            else if (portrait)
            {
                // Isolated Lounge Experiment path: when disabled or silent, pure native display clip!
                if (LoungeFacialExperiment.TrySamplePortraitOverride(
                        boundCharId,
                        out FacialMood loungeMood,
                        out float loungeMul,
                        out float loungeLip,
                        out LipEmotionKind loungeLipKind,
                        out _))
                {
                    targetMood = loungeMood;
                    moodMul = loungeMul * FacialConfig.Intensity;
                    targetLipOpen = loungeLip;
                    lipKind = loungeLipKind;
                }
                else
                {
                    // Smoothly decay any leftover experiment weights back to 0 so toggling off is 100% clean
                    targetMood = FacialMood.Neutral;
                    moodMul = 0f;
                    targetLipOpen = 0f;
                }
            }
            else
            {
                // Raid priority arbitration (P2 -> P7)
                ResolveRaidMood(st, actorPlayer, now, out targetMood, out float eventScale);
                moodMul *= eventScale;

                if (FacialConfig.LipSyncEnabled && now >= st.VoiceStartedAt && now < st.VoiceEndAt)
                {
                    targetLipOpen = FacialLipSyncEnvelope.Sample(st.VoiceEnvelope, now - st.VoiceStartedAt, st.VoiceDuration);
                    lipKind = st.VoiceLipKind;
                }
                else
                {
                    lipKind = FacialPresets.Get(map.Archetype, targetMood).LipKind;
                }
            }

            // Trigger subtle physiological transition blink when mood changes meaningfully
            if (targetMood != st.LastResolvedMood)
            {
                bool bigJump = (st.LastResolvedMood == FacialMood.Neutral && targetMood != FacialMood.Neutral) ||
                               (targetMood == FacialMood.ShockedHurt || targetMood == FacialMood.AnxiousWorried ||
                                targetMood == FacialMood.FriendlySmile || targetMood == FacialMood.AffectionWarm);
                if (bigJump && targetMood != FacialMood.PainBurst)
                    TriggerTransitionBlink(st, now);
                st.LastResolvedMood = targetMood;
            }
            st.LastMoodWeight = moodMul;

            // --- Step 2: Smooth per-slot weights with asymmetric attack / release ---
            var preset = FacialPresets.Get(map.Archetype, targetMood);
            float attackT = 1f - Mathf.Exp(-preset.AttackRate * dt);
            float releaseT = 1f - Mathf.Exp(-preset.ReleaseRate * dt);

            float targetSuppress = (preset.SuppressSmileNoise && moodMul > 0.05f) ? 1f : 0f;
            st.SmoothedSuppressSmile = Mathf.Lerp(st.SmoothedSuppressSmile, targetSuppress,
                targetSuppress > st.SmoothedSuppressSmile ? attackT : releaseT);

            // Smooth lip-sync (fast open 28/s, natural close 16/s)
            float lipRate = targetLipOpen > st.SmoothedLipOpen ? 28f : 16f;
            st.SmoothedLipOpen = Mathf.Lerp(st.SmoothedLipOpen, targetLipOpen, 1f - Mathf.Exp(-lipRate * dt));
            if (st.SmoothedLipOpen < 0.004f) st.SmoothedLipOpen = 0f;

            // Build target array for all logical slots without heap allocation
            // Fast loop: decay all slots toward 0 unless set by active preset
            for (int s = 0; s < FacialChannelMap.SlotCount; s++)
            {
                float targetVal = 0f;
                for (int k = 0; k < preset.Weights.Length; k++)
                {
                    if ((int)preset.Weights[k].Slot == s)
                    {
                        targetVal = preset.Weights[k].Weight * moodMul;
                        break;
                    }
                }
                float cur = st.SlotCur[s];
                float alpha = targetVal > cur ? attackT : releaseT;
                float next = cur + (targetVal - cur) * alpha;
                if (next < 0.05f && targetVal <= 0f) next = 0f;
                st.SlotCur[s] = next;
            }

            // --- Step 3: Compose final BlendShapes over base clip + blink + emotion-stratified lip-sync ---
            int shapeCount = motion.ShapeCount;
            if (composedWeightsScratch.Length < shapeCount)
                composedWeightsScratch = new float[shapeCount];

            // Start with base clip weights + native blink (offset by per-actor BlinkPhaseOffset in raid).
            // Use `portrait` (not `presentationActive`) so raid FreeCam (`inspecting == true`) never bleeds
            // Lounge `display`-clip smiles (e.g. Ksenia 45.7% / Andoris 61.7%) onto live combat dolls!
            float blinkTime = portrait ? animTime : (animTime + st.BlinkPhaseOffset);
            float extraBlink = ComputeTransitionBlinkClosure(st, now, map.SafeMaxBlinkWeight);
            motion.SampleBaseFaceWeights(portrait, animTime, blinkTime, extraBlink, composedWeightsScratch);

            // Suppress baked smile noise (e.g. Ksenia Mouth_Smile=45.7/100) on negative/tense expressions!
            if (st.SmoothedSuppressSmile > 0.005f)
            {
                float keep = 1f - st.SmoothedSuppressSmile;
                for (int i = 0; i < shapeCount; i++)
                {
                    if (map.IsSmileChannel[i])
                        composedWeightsScratch[i] *= keep;
                }
            }

            // Apply smoothed logical mood slots (take Max so we never double-stack past 100)
            for (int s = 0; s < FacialChannelMap.SlotCount; s++)
            {
                float w = st.SlotCur[s];
                if (w <= 0.05f) continue;
                int shapeIdx = map.SlotToShape[s];
                if (shapeIdx < 0 || shapeIdx >= shapeCount) continue;

                // Cap eyelid close slots at safe verified blink weight (avoids eyelash flip!)
                if (map.IsEyelidChannel[shapeIdx])
                    w = Mathf.Min(w, map.SafeMaxBlinkWeight);

                if (w > composedWeightsScratch[shapeIdx])
                    composedWeightsScratch[shapeIdx] = Mathf.Min(100f, w);
            }

            // Apply 20Hz Emotion-Stratified Lip-Sync
            if (st.SmoothedLipOpen > 0.005f)
            {
                ApplyEmotionStratifiedLipSync(map, composedWeightsScratch, shapeCount, st.SmoothedLipOpen, lipKind, portrait);
            }

            // Write only dirty channels (>0.05 delta) to SkinnedMeshRenderer!
            for (int i = 0; i < shapeCount; i++)
            {
                float finalW = Mathf.Clamp(composedWeightsScratch[i], 0f, 100f);
                if (Mathf.Abs(lastWeights[i] - finalW) < 0.05f) continue;
                renderer.SetBlendShapeWeight(i, finalW);
                lastWeights[i] = finalW;
            }
        }

        private static void ResolveRaidMood(
            ActorFacialState st,
            Player actor,
            float now,
            out FacialMood mood,
            out float scale)
        {
            mood = FacialMood.Neutral;
            scale = 1.0f;

            // Fire delayed follow-up mood if scheduled
            if (st.PendingAt > 0f && now >= st.PendingAt)
            {
                st.PendingAt = -1f;
                PushTimedMood(st, st.PendingMood, st.PendingDuration, priority: 6, strength: st.PendingStrength);
            }

            // P2: Acute bullet/explosion pain flinch
            if (now < st.PainUntil)
            {
                mood = FacialMood.PainBurst;
                scale = st.PainStrength;
                return;
            }

            // P3: Downed patient or critical HP (<42%)
            bool isDowned = actor != null && CharacterAudio.IsPlayerDowned(actor);
            if (isDowned)
            {
                mood = FacialMood.WeakExhausted;
                scale = 1.0f;
                return;
            }
            if (actor?.HealthController != null)
            {
                try
                {
                    float hpNorm = actor.HealthController.GetBodyPartHealth(EBodyPart.Common, false).Normalized;
                    if (hpNorm < 0.42f)
                    {
                        mood = FacialMood.WeakExhausted;
                        scale = Mathf.Lerp(0.75f, 1.0f, Mathf.InverseLerp(0.42f, 0.20f, hpNorm));
                        return;
                    }
                }
                catch { }
            }

            // P4: Active Rescue Crisis (Commander downed -> standing escorts rush with vivid AnxiousWorried!)
            if (st.IsFriendly && !st.IsLocal)
            {
                if (EchelonRuntime.IsCommanderDowned)
                {
                    mood = FacialMood.AnxiousWorried;
                    scale = 1.0f;
                    st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 0.5f);
                    return;
                }
                if (actor != null && EchelonRuntime.TryGetMember(actor.ProfileId, out var mem) && mem != null)
                {
                    if (mem.HasUrgentRescueTask || mem.IsPrimaryRescuer)
                    {
                        mood = FacialMood.AnxiousWorried;
                        scale = 0.96f;
                        return;
                    }
                    if (mem.IsBagOpenByCommander)
                    {
                        bool hi = IsHighAffinityDoll(st.BoundCharId);
                        mood = hi ? FacialMood.AffectionWarm : FacialMood.FriendlySmile;
                        scale = 0.92f;
                        st.GazeAtCommanderUntil = Mathf.Max(st.GazeAtCommanderUntil, now + 0.4f);
                        return;
                    }
                }
            }

            // P5: Active Timed Event / Voice Mood (Companion 27 scenes, 19 commands, kills, loot, exfil, FF)
            if (now < st.EventUntil && st.EventMood != FacialMood.Neutral)
            {
                mood = st.EventMood;
                scale = st.EventStrength;
                return;
            }

            // P6: Continuous Combat / Firing / ADS Focus
            bool aiming = actor?.ProceduralWeaponAnimation != null && actor.ProceduralWeaponAnimation.IsAiming;
            if (aiming || now < st.CombatUntil || (now - st.LastFiredAt) < 2.4f)
            {
                mood = FacialMood.CombatFocus;
                scale = (now - st.LastFiredAt) < 0.65f ? 1.0f : 0.82f;
                return;
            }

            // P7: Calm Neutral Baseline
            mood = FacialMood.Neutral;
            scale = 1.0f;
        }

        private static float ComputeTransitionBlinkClosure(ActorFacialState st, float now, float safeMaxBlink)
        {
            if (st.TransitionBlinkStartedAt <= 0f) return 0f;
            float age = now - st.TransitionBlinkStartedAt;
            if (age < 0f || age >= st.TransitionBlinkDuration) return 0f;
            float u = age / st.TransitionBlinkDuration;
            float wave = Mathf.Sin(u * Mathf.PI);
            return wave * wave * safeMaxBlink;
        }

        private static void ApplyEmotionStratifiedLipSync(
            FacialChannelMap map,
            float[] weights,
            int shapeCount,
            float open01,
            LipEmotionKind lipKind,
            bool portrait)
        {
            // Keep close-up Lounge portrait mouth slightly gentler so lips never over-stretch
            float maxAmp = portrait ? 62f : (map.Archetype == FacialArchetype.MaleCommander ? 68f : 78f);
            float amp = Mathf.Clamp01(open01) * maxAmp;

            // Soften static closed-mouth smile slightly while speaking wide so lips deform naturally
            int smileIdx = map.Resolve(FacialSlot.MouthSmile);
            if (smileIdx >= 0 && smileIdx < shapeCount && open01 > 0.15f)
                weights[smileIdx] *= (1f - 0.42f * open01);

            switch (lipKind)
            {
                case LipEmotionKind.Happy:
                {
                    int happyIdx = map.Resolve(FacialSlot.MouthHappy);
                    int openIdx = map.Resolve(FacialSlot.MouthOpen);
                    if (happyIdx >= 0 && happyIdx < shapeCount)
                        weights[happyIdx] = Mathf.Max(weights[happyIdx], amp * 0.95f);
                    if (openIdx >= 0 && openIdx < shapeCount && openIdx != happyIdx)
                        weights[openIdx] = Mathf.Max(weights[openIdx], amp * 0.45f);
                    break;
                }
                case LipEmotionKind.Angry:
                {
                    int angIdx = map.Resolve(FacialSlot.MouthAnger);
                    int teethIdx = map.Resolve(FacialSlot.MouthTeethAnger);
                    if (angIdx >= 0 && angIdx < shapeCount)
                        weights[angIdx] = Mathf.Max(weights[angIdx], amp * 1.05f);
                    if (teethIdx >= 0 && teethIdx < shapeCount && teethIdx != angIdx)
                        weights[teethIdx] = Mathf.Max(weights[teethIdx], amp * 0.55f);
                    break;
                }
                case LipEmotionKind.Pain:
                case LipEmotionKind.Sad:
                {
                    int surpIdx = map.Resolve(FacialSlot.MouthSurprise);
                    int sadIdx = map.Resolve(FacialSlot.MouthSad);
                    if (surpIdx >= 0 && surpIdx < shapeCount)
                        weights[surpIdx] = Mathf.Max(weights[surpIdx], amp * 0.82f);
                    if (sadIdx >= 0 && sadIdx < shapeCount && sadIdx != surpIdx)
                        weights[sadIdx] = Mathf.Max(weights[sadIdx], amp * 0.62f);
                    break;
                }
                case LipEmotionKind.Tense:
                {
                    int openIdx = map.Resolve(FacialSlot.MouthOpen);
                    int angIdx = map.Resolve(FacialSlot.MouthAnger);
                    if (openIdx >= 0 && openIdx < shapeCount)
                        weights[openIdx] = Mathf.Max(weights[openIdx], amp * 0.78f);
                    if (angIdx >= 0 && angIdx < shapeCount && angIdx != openIdx)
                        weights[angIdx] = Mathf.Max(weights[angIdx], amp * 0.42f);
                    break;
                }
                default:
                {
                    int openIdx = map.Resolve(FacialSlot.MouthOpen);
                    int smallIdx = map.Resolve(FacialSlot.MouthOpenSmall);
                    if (openIdx >= 0 && openIdx < shapeCount)
                        weights[openIdx] = Mathf.Max(weights[openIdx], amp * 0.88f);
                    else if (smallIdx >= 0 && smallIdx < shapeCount)
                        weights[smallIdx] = Mathf.Max(weights[smallIdx], amp * 0.88f);
                    break;
                }
            }
        }

        private static bool DoesAuditionApply(bool portrait, bool isLocal, bool isFriendly, int bodyId)
        {
            if (!FacialConfig.AuditionEnabled) return false;
            switch (FacialConfig.AuditionTarget)
            {
                case FacialAuditionTarget.PortraitOrSelf:
                    return portrait || isLocal;
                case FacialAuditionTarget.NearestEscort:
                    return !portrait && isFriendly && !isLocal &&
                           (nearestAuditionEscortBodyId == 0 || bodyId == nearestAuditionEscortBodyId);
                case FacialAuditionTarget.AllVisibleDolls:
                    return true;
                default:
                    return false;
            }
        }

        // ===================== ±5° MICRO EYE-GAZE SOLVER =====================
        /// <summary>
        /// Applies strictly clamped (±5.0° yaw / ±3.5° pitch) micro eye-gaze onto GFL2's 64–67mm orbital socket
        /// (`Face_Base_Eye_L/R`) during non-combat interactions, Bag_Open, LookoutWatch, Rescue, and optional Lounge audition.
        /// Automatically locks strictly forward (0°) during gunfights / pain / hostile combat so eyes NEVER drift!
        /// </summary>
        internal static void ApplyEyeGaze(
            int bodyId,
            bool portrait,
            bool dead,
            bool ownFullPose,
            Transform headBone,
            Transform baseEyeL,
            Transform baseEyeR,
            Quaternion baseEyeLRestLocal,
            Quaternion baseEyeRRestLocal)
        {
            if (baseEyeL == null || baseEyeR == null || headBone == null)
                return;

            // Always start cleanly from rest eye orientation unless gaze is active
            if (dead || ownFullPose || !FacialConfig.EyeGazeEnabled)
            {
                if (!ownFullPose)
                {
                    baseEyeL.localRotation = baseEyeLRestLocal;
                    baseEyeR.localRotation = baseEyeRRestLocal;
                }
                return;
            }

            if (!StatesByBody.TryGetValue(bodyId, out var st))
            {
                baseEyeL.localRotation = baseEyeLRestLocal;
                baseEyeR.localRotation = baseEyeRRestLocal;
                return;
            }

            float now = Time.unscaledTime;
            float dt = st.LastGazeEvalTime > 0f
                ? Mathf.Clamp(now - st.LastGazeEvalTime, 0.0005f, 0.08f)
                : 0.016f;
            st.LastGazeEvalTime = now;

            float targetYawDeg = 0f;
            float targetPitchDeg = 0f;
            bool hasTarget = false;

            // Determine gaze target position (if permitted by combat lockout)
            bool auditionGaze = FacialConfig.AuditionLookAtCamera &&
                                DoesAuditionApply(portrait, st.IsLocal, st.IsFriendly, bodyId);

            if (!portrait && !auditionGaze && FacialConfig.RaidPerformance && st.Performance != null &&
                st.Performance.Gaze(st, now, dt, headBone, baseEyeL, baseEyeR, baseEyeLRestLocal, baseEyeRRestLocal))
                return;
            if (auditionGaze)
            {
                Camera cam = portrait ? ResolvePortraitCamera(st, headBone) : Camera.main;
                if (cam != null)
                    hasTarget = ComputeHeadLocalGazeAngles(headBone, cam.transform.position, 5.0f, 3.5f, out targetYawDeg, out targetPitchDeg);
            }
            else if (portrait)
            {
                // Portrait soft gaze only during active Lounge experiment voice audition
                if (LoungeFacialExperiment.TrySamplePortraitOverride(st.BoundCharId, out _, out _, out _, out _, out bool wantCamGaze) &&
                    wantCamGaze)
                {
                    Camera pCam = ResolvePortraitCamera(st, headBone);
                    if (pCam != null)
                        hasTarget = ComputeHeadLocalGazeAngles(headBone, pCam.transform.position, 3.5f, 2.5f, out targetYawDeg, out targetPitchDeg);
                }
            }
            else if (st.IsFriendly && !st.IsLocal)
            {
                // Strict Combat Lockout: NEVER glance away during firing, combat focus, fierce protect, or pain!
                bool inCombatLock = now < st.PainUntil ||
                                    (now - st.LastFiredAt) < 3.2f ||
                                    st.LastResolvedMood == FacialMood.CombatFocus ||
                                    st.LastResolvedMood == FacialMood.FierceProtect ||
                                    st.LastResolvedMood == FacialMood.AngryFierce;

                if (!inCombatLock)
                {
                    if (now < st.GazeAtCommanderUntil || EchelonRuntime.IsCommanderDowned)
                    {
                        var main = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance?.MainPlayer : null;
                        if (main != null)
                        {
                            Vector3 cmdEyePos = main.PlayerBones?.Head != null
                                ? main.PlayerBones.Head.position
                                : (main.Position + Vector3.up * 1.55f);
                            float distSq = (cmdEyePos - headBone.position).sqrMagnitude;
                            if (distSq > 0.16f && distSq <= 196f) // 0.4m .. 14m
                            {
                                hasTarget = ComputeHeadLocalGazeAngles(headBone, cmdEyePos, 5.0f, 3.5f, out targetYawDeg, out targetPitchDeg);
                            }
                        }
                    }
                    else if (st.IsLookoutScanning && now < st.LookoutScanUntil)
                    {
                        // Gentle ±4° left-right cautious lookout scan while guarding Commander!
                        targetYawDeg = Mathf.Sin(now * 1.15f + st.BlinkPhaseOffset) * 4.0f;
                        targetPitchDeg = 0f;
                        hasTarget = true;
                    }
                    else
                    {
                        st.IsLookoutScanning = false;
                    }
                }
            }

            // Trigger subtle Gaze-Shift Blink on newly locking onto Commander!
            if (hasTarget && !st.WasGazingAtTarget)
                TriggerTransitionBlink(st, now);
            st.WasGazingAtTarget = hasTarget;

            // Smooth orbital tracking (saccade-like 12/s approach, 6/s return)
            float speed = hasTarget ? 12f : 6f;
            float blend = 1f - Mathf.Exp(-speed * dt);
            st.SmoothedEyeYawDeg = Mathf.Lerp(st.SmoothedEyeYawDeg, targetYawDeg, blend);
            st.SmoothedEyePitchDeg = Mathf.Lerp(st.SmoothedEyePitchDeg, targetPitchDeg, blend);

            if (Mathf.Abs(st.SmoothedEyeYawDeg) < 0.04f && Mathf.Abs(st.SmoothedEyePitchDeg) < 0.04f)
            {
                baseEyeL.localRotation = baseEyeLRestLocal;
                baseEyeR.localRotation = baseEyeRRestLocal;
                return;
            }

            // Verified GFL2 Head_M & Face_Base_Eye_L/R rest axes: +X right, +Y up, +Z forward (identity bind).
            // Yaw rotates around +Y; pitch rotates around +X (negative X-angle tilts +Z upward).
            Quaternion delta = Quaternion.Euler(-st.SmoothedEyePitchDeg, st.SmoothedEyeYawDeg, 0f);
            baseEyeL.localRotation = baseEyeLRestLocal * delta;
            baseEyeR.localRotation = baseEyeRRestLocal * delta;
        }

        private static Camera ResolvePortraitCamera(ActorFacialState st, Transform headBone)
        {
            if (st.CachedPortraitCamera != null)
                return st.CachedPortraitCamera;
            if (!st.PortraitCameraLookedUp && headBone != null)
            {
                st.PortraitCameraLookedUp = true;
                var pmv = headBone.GetComponentInParent<EFT.UI.PlayerModelView>();
                if (pmv != null)
                    st.CachedPortraitCamera = pmv.GetComponentInChildren<Camera>(true);
            }
            return st.CachedPortraitCamera != null ? st.CachedPortraitCamera : Camera.main;
        }

        private static bool ComputeHeadLocalGazeAngles(
            Transform headBone,
            Vector3 worldTarget,
            float maxYawDeg,
            float maxPitchDeg,
            out float yawDeg,
            out float pitchDeg)
        {
            yawDeg = 0f;
            pitchDeg = 0f;

            Vector3 localDir = headBone.InverseTransformPoint(worldTarget);
            float mag = localDir.magnitude;
            if (mag < 0.05f) return false;
            localDir /= mag;

            // Only engage eye-gaze when target is inside natural ±62° front cone (prevents unnatural wall-eye!)
            if (localDir.z < 0.45f) return false;

            float rawYaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            float horiz = Mathf.Sqrt(localDir.x * localDir.x + localDir.z * localDir.z);
            float rawPitch = Mathf.Atan2(localDir.y, Mathf.Max(0.01f, horiz)) * Mathf.Rad2Deg;

            // Proportional soft gain so small glances feel natural and never slam against orbital walls
            yawDeg = Mathf.Clamp(rawYaw * 0.22f, -maxYawDeg, maxYawDeg);
            pitchDeg = Mathf.Clamp(rawPitch * 0.18f, -maxPitchDeg, maxPitchDeg);
            return true;
        }
    }
}
