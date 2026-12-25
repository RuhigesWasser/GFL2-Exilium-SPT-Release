using System;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        // Short-lived positions, never player references. Does not change AI, visibility,
        // weapon orientation, player input or the map's hearing rules.
        internal static void NotifyNearbyShot(int sourceId, Vector3 muzzle, bool suppressed)
        {
            if (!FacialConfig.RaidPerformance || sourceId == 0) return;
            float now = Time.unscaledTime;
            float range = suppressed ? 6f : 21f;
            foreach (var pair in StatesByBody)
            {
                var st = pair.Value;
                if (st.BodyId == sourceId || st.IsPortrait || st.Performance == null ||
                    now - st.LastEvalUnscaledTime > .42f || st.CachedPlayer == null) continue;
                float ds = (st.CachedPlayer.Position - muzzle).sqrMagnitude;
                if (ds > range * range || ds < .04f) continue;
                // Only convey direction through the face for the visible squad. No enemy
                // target search. A report from behind only produces a blink and tension.
                st.Performance.Report(now, muzzle, .34f + .66f * (1f - Mathf.Sqrt(ds) / range),
                    st.IsFriendly || st.IsLocal);
            }
        }

        private static void NotifyRaidListeners(ActorFacialState speaker, Player actor, float now, float duration)
        {
            if (actor == null) return;
            Vector3 where = actor.PlayerBones?.Head != null ? actor.PlayerBones.Head.position : actor.Position + Vector3.up * 1.52f;
            foreach (var pair in StatesByBody)
            {
                var st = pair.Value;
                if (st == speaker || st.Performance == null || st.IsPortrait || (!st.IsFriendly && !st.IsLocal)
                    || st.CachedPlayer == null || now - st.LastEvalUnscaledTime > .50f) continue;
                if ((st.CachedPlayer.Position - where).sqrMagnitude > 13f * 13f) continue;
                if (speaker.IsLocal && speaker.BoundCharId == "gfl2.commandermale.cn29186" &&
                    !st.IsLocal && st.IsFriendly && FacialConfig.PersonalRaidFaces)
                    st.Performance.ReplyToCommander(st, speaker.Performance.key, now, duration);
                float before = st.Performance.heard;
                st.Performance.HearLine(st, now, where, duration, speaker.Performance.intent);
                if (before != st.Performance.heard) st.Performance.RememberSpeaker(speaker.BodyId);
            }
        }

        private enum RaidIntent : byte { Quiet, Talk, Answer, Watch, Listen, Left, Right, Forward,
            Command, Warn, Engage, Check, Inspect, Disagree, Relief, Wounded, Winded, Question }

        private sealed partial class RaidPerformance
        {
            internal RaidIntent intent;
            internal float shot = -90, priorShot = -90, burstAt = -90, heat, recoil;
            internal float task = -90, taskEnd = -90, malfunction = -90;
            internal float impact = -90, wound, concussion, recovery = -90;
            internal float report = -90, reportPower, reportEnd = -90;
            internal float heard = -90, heardEnd = -90, heardWeight;
            internal float scan = -90, lastBag = -90, lastClose = -90, motivation = -90;
            internal float phrase = -90, phraseEnd = -90, emphasis, nextEmphasis;
            internal float tension, exert, speed, breathPhase, load, resting, focus, talk, listen, heldBreath;
            internal float aim, gear, effort, crouch, inhale, lineLift, cleanRelease, strain, alert;
            internal float lastVisible = -90, headTurn, shift, side, accentSide;
            internal bool scope, shoulderLeft, aimed, running, crouched, spent, isBag, critical, headLow;
            internal Vector3 speakerPoint, soundPoint;
            internal int signals, nativeIndex = -1;
            internal string key;
            private uint rng;

            internal RaidPerformance(int bodyId)
            {
                unchecked { rng = (uint)bodyId * 747796405u + 2891336453u; }
                if (rng == 0) rng = 0x975fa91u;
                breathPhase = Roll(0, 6.28f);
                side = Sign();
                shift = side;
                accentSide = side;
            }

            // Per-actor sequence. Never advance UnityEngine.Random or the host game's RNG.
            private float Roll(float lo, float hi)
            {
                uint x = rng;
                x ^= x << 13; x ^= x >> 17; x ^= x << 5;
                rng = x;
                return lo + (hi - lo) * ((x & 0xFFFFFFu) / 16777216f);
            }
            private float Sign() => Roll(0, 1) < .5f ? -1f : 1f;
            private static float Sat(float a) => Mathf.Clamp01(a);
            private static float Ease(float v) { v = Sat(v); return v * v * (3f - 2f * v); }
            private static float Window(float t, float onset, float stay, float tail)
            {
                if (t < 0 || t >= onset + stay + tail) return 0;
                return Ease(t / onset) * (1f - Ease((t - onset - stay) / tail));
            }
            private static float Follow(float cur, float goal, float dt, float rise, float fall)
                => cur + (goal - cur) * (1f - Mathf.Exp(-dt / (cur < goal ? rise : fall)));

            internal void Fired(float now)
            {
                if (now - shot < .022f) return;
                if (now - shot > 2.5f) { heat = 0; shift = Sign(); }
                if (now - shot > .49f) burstAt = now;
                priorShot = shot; shot = now;
                heat = Mathf.Min(1, heat + .31f * (1f - heat * .85f));
                recoil = Mathf.Max(.32f, 1f - .72f * heat);
                tension = Mathf.Max(tension, .54f + .42f * heat);
                taskEnd = Math.Min(taskEnd, now);
                reportEnd = heardEnd = now;
                scan = -90;
                if (now < phraseEnd) intent = RaidIntent.Engage;
                nextFix = 0;
                signals++;
            }

            internal void Hit(float now, float amount, bool blast)
            {
                bool again = now - impact < .1f;
                if (!again) { side = Sign(); wound = Mathf.Clamp(amount, .25f, 1); }
                else wound = Mathf.Max(wound, Sat(amount));
                if (blast || !again) concussion = blast ? 1 : 0;
                tension = Mathf.Max(tension, .84f);
                impact = now;
                if (now < phraseEnd) intent = RaidIntent.Wounded;
                taskEnd = reportEnd = heardEnd = now;
                nextFix = 0;
                scan = -90;
            }

            bool justHelped;
            internal void Revived(float now, bool patient)
            {
                recovery = now; justHelped = patient;
                if (patient) { strain = .82f; impact = -90; }
                tension = .38f;
                nextFix = 0; signals++;
            }

            internal void WeaponTask(float now, bool jam)
            {
                if (jam)
                {
                    if (now - malfunction < .32f) return;
                    malfunction = now;
                }
                else if (now < taskEnd && now - task < .75f) return;
                task = now;
                taskEnd = now + (jam ? 1.65f : 2.04f);
                nextFix = 0;
                tension = Mathf.Max(tension, jam ? .68f : .38f);
                signals++;
            }

            internal void Scene(string name, float now, ActorFacialState st)
            {
                if (FacialConfig.PersonalRaidFaces) RememberScene(name, now);
                if (name == "LookoutWatch" || name == "Idle_LookoutWatch")
                {
                    if (now - scan > .30f)
                    {
                        scan = now; nextFix = 0;
                        scanSide = living == null ? Sign() : (shoulderLeft ? -1f : 1f);
                    }
                    st.IsLookoutScanning = true;
                    st.LookoutScanUntil = scan + 5.5f;
                }
                else if (name == "Bag_Open" || name == "Bag_Close")
                {
                    bool open = name == "Bag_Open";
                    if (now - (open ? lastBag : lastClose) > .35f)
                    {
                        if (open) lastBag = now; else lastClose = now;
                        motivation = now; signals++; nextFix = 0;
                    }
                }
                else if (name == "Cmd_Covering")
                    PushTimedMood(st, FacialMood.CombatFocus, 2.2f, 5, .92f);
            }

            internal void Report(float now, Vector3 where, float power, bool respond)
            {
                if (now - shot < .25f || now - impact < .35f) return;
                tension = Mathf.Max(tension, power * .93f);
                if (now - report < 1.12f) return;
                reportPower = power;
                report = now;
                soundPoint = where;
                reportEnd = respond ? now + Roll(.65f, 1.3f) : now;
                nextFix = 0;
            }

            internal void HearLine(ActorFacialState st, float now, Vector3 where, float seconds, RaidIntent reason)
            {
                if (st.VoiceEndAt > now + .18f || now - heard < .54f || now - shot < .82f) return;
                bool warn = reason == RaidIntent.Engage || reason == RaidIntent.Warn ||
                    reason == RaidIntent.Listen || reason == RaidIntent.Wounded || reason == RaidIntent.Command;
                heardWeight = warn ? 1f : .55f;
                if (warn) tension = Mathf.Max(tension, .38f);
                speakerPoint = where;
                heard = now + Roll(.10f, .32f);
                heardEnd = heard + Mathf.Clamp(seconds * Roll(.50f, .89f), .65f, 2.9f);
                nextFix = Mathf.Min(nextFix, heard);
            }

            // Use exact scene keys for ambiguous events. A weapon failure is not a broken
            // limb. A hold-fire order does not mean that a gun was fired.
            static string SceneFromClip(string name, string path)
            {
                if (string.IsNullOrEmpty(path)) return name;
                if (name != "InteractionLine" && name != "Rescue" && name != "CmdrOrder" && name != "SquadCall")
                    return name;
                int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
                string stem = slash >= 0 ? path.Substring(slash + 1) : path;
                if (name == "Rescue" && stem.EndsWith("_rescued.wav", StringComparison.OrdinalIgnoreCase)) return "Rescued";
                if (name == "CmdrOrder")
                {
                    if (stem.StartsWith("order_followholdfire_", StringComparison.OrdinalIgnoreCase)) return "Order_FollowHoldFire";
                    if (stem.StartsWith("order_followfire_", StringComparison.OrdinalIgnoreCase)) return "Order_FollowFire";
                    if (stem.StartsWith("order_pushassault_", StringComparison.OrdinalIgnoreCase)) return "Order_PushAssault";
                }
                if (name != "InteractionLine") return name;
                if (path.IndexOf("cmdr_boss/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("doll_nemesis/", StringComparison.OrdinalIgnoreCase) >= 0) return "OnFirstContact";
                if (stem.StartsWith("heal_thank_", StringComparison.OrdinalIgnoreCase)) return "ThankYou";
                if (stem.StartsWith("heal_give_", StringComparison.OrdinalIgnoreCase)) return "Ack_DollHealOrHurt";
                if (stem.StartsWith("loot_gold_", StringComparison.OrdinalIgnoreCase) ||
                    stem.StartsWith("gold_duo_", StringComparison.OrdinalIgnoreCase)) return "Loot_Gold";
                if (stem.StartsWith("loot_tech_", StringComparison.OrdinalIgnoreCase)) return "Loot_Tech";
                if (stem.StartsWith("loot_med_", StringComparison.OrdinalIgnoreCase)) return "Loot_Med";
                if (stem.StartsWith("loot_food_", StringComparison.OrdinalIgnoreCase)) return "Loot_Food";
                if (stem.StartsWith("night_nvg_", StringComparison.OrdinalIgnoreCase)) return "Night_NVG";
                if (stem.StartsWith("weather_rain_", StringComparison.OrdinalIgnoreCase)) return "Weather_RainFog";
                if (stem.StartsWith("clutch_survival_", StringComparison.OrdinalIgnoreCase)) return "Clutch_Survival";
                return name;
            }

            internal void Voice(ActorFacialState st, string label, string path, EPhraseTrigger fallback, bool warm, float now,
                ref FacialMood mood, ref LipEmotionKind lip, ref int priority, ref bool contact)
            {
                string name = string.IsNullOrEmpty(label) ? fallback.ToString() : label;
                int colon = name.LastIndexOf(':');
                if (colon >= 0 && colon + 1 < name.Length) name = name.Substring(colon + 1);
                name = SceneFromClip(name, path);
                // All turns in this game dialogue share one label. Role comes from the
                // actual revival callback and never from a guessed t1/t2 filename.
                if (name == "Rescue" && justHelped && now - recovery < 24f && impact < recovery)
                    name = "Rescued";
                if (FacialConfig.PersonalRaidFaces) SignatureLine(name, path, now, st.VoiceEndAt, st);
                bool duplicate = name == key && now - phrase < .15f;
                key = name;
                phrase = now; phraseEnd = st.VoiceEndAt; motivation = now;
                if (!duplicate) { signals++; accentSide = Sign(); nextEmphasis = now + .14f; }
                emphasis = .25f; nextFix = 0;
                intent = RaidIntent.Talk;
                switch (name)
                {
                    case "Rescued": case "Bag_Open": case "Bag_Close": case "Ack_BagClose":
                    case "Greetings": case "ThankYou": case "Cmd_ThankYou": case "Cmd_GoodWork":
                    case "Cmd_GreetingOrReady": case "Praise_DollRescueSave": case "Cooperation":
                    case "Loot_Tech": case "Loot_Med": case "Loot_Food": case "Loot_Booze":
                    case "Cmdr_LootTech": case "Cmdr_LootMed": case "Cmdr_LootFoodBooze":
                        Scene(name, now, st);
                        intent = RaidIntent.Answer;
                        mood = warm ? FacialMood.AffectionWarm : FacialMood.FriendlySmile;
                        lip = LipEmotionKind.Happy; contact = true; priority = 5; break;
                    case "CoopKill": case "Exfil": case "Loot_Gold": case "Clutch_Survival": case "KillStreak_5": case "LongHeadshot":
                    case "Exfil_Final5s": case "ExitLocated": case "LootKey": case "LootMoney":
                    case "GoodWork": case "OnGoodWork": case "Cmdr_LootGold": case "Cmdr_ClutchSurvival":
                    case "Cmdr_KillHighlight": case "Cmdr_ExfilFinal5s":
                        intent = RaidIntent.Relief; mood = FacialMood.Cheerful;
                        lip = LipEmotionKind.Happy; contact = true; priority = 5; break;
                    case "OnWeaponMisfired": case "WeaponBroken": case "OnWeaponJammed":
                        intent = RaidIntent.Check; mood = FacialMood.ShockedHurt;
                        lip = LipEmotionKind.Tense; priority = 5; contact = false;
                        WeaponTask(now, true); break;
                    case "OnWeaponReload": case "OnOutOfAmmo":
                        intent = RaidIntent.Check; mood = FacialMood.AlertTense;
                        lip = LipEmotionKind.Tense; priority = 4; contact = false;
                        if (now - task > .8f) WeaponTask(now, false); break;
                    case "LookoutWatch": case "Idle_LookoutWatch":
                        Scene(name, now, st); intent = RaidIntent.Watch;
                        // The lookout scene has its own timing. Keep its voice independent.
                        if (st.EventMood != FacialMood.AlertTense || st.EventUntil < now)
                            PushTimedMood(st, FacialMood.AlertTense, 4f, 4, .82f);
                        mood = FacialMood.Neutral; lip = LipEmotionKind.Tense; contact = false; break;
                    case "Order_FollowHoldFire": case "HoldFire": case "HoldPosition":
                    case "Order_HoldPosition": case "Stop": case "Silence": case "Stealth":
                    case "Defense": case "Cmd_LootCover": case "Cmd_DoorAction":
                        intent = RaidIntent.Command; mood = FacialMood.AlertTense;
                        lip = LipEmotionKind.Tense; priority = 4; contact = false; break;
                    case "LeftFlank": case "RightFlank": case "InTheFront": case "OnSix":
                        intent = name == "LeftFlank" ? RaidIntent.Left : name == "RightFlank" ? RaidIntent.Right : RaidIntent.Forward;
                        mood = FacialMood.CombatFocus; lip = LipEmotionKind.Tense; contact = false; break;
                    case "Patrol": case "OnEnemyConversation": case "NoisePhrase": case "LocateHostiles":
                    case "LostVisual": case "OnLostVisual": case "Look": case "Cmdr_SpotThreat":
                    case "Cmd_CalloutSniper": case "SniperPhrase": case "Cmdr_WeatherRainFog":
                    case "Weather_RainFog": case "Night_NVG": case "Cmdr_NightNvg":
                        intent = RaidIntent.Listen; mood = FacialMood.AlertTense;
                        lip = LipEmotionKind.Tense; contact = false; break;
                    case "Attention": case "Warning": case "Mine": case "Rat": case "Grenade":
                    case "GetInCover": case "GetBack": case "Down": case "HandsUp":
                    case "UnderFire": case "OnEnemyGrenade": case "OnFirstContact":
                    case "Cmd_CalloutEnemy": case "Cmdr_GrenadeThrow": case "Cmdr_MeleeSwitch":
                    case "OnSwitchToMeleeWeapon": case "Zombie": case "Follower":
                        intent = RaidIntent.Warn; contact = false;
                        if (mood == FacialMood.Neutral) mood = FacialMood.AlertTense;
                        lip = LipEmotionKind.Tense; break;
                    case "ProtectCmdr": case "Protect_Commander":
                        intent = RaidIntent.Engage; mood = FacialMood.FierceProtect;
                        lip = LipEmotionKind.Angry; priority = 7; contact = false; break;
                    case "Combat": case "Cover": case "Assault": case "Cmd_CoverMe": case "Cmd_Covering":
                    case "Ack_DollReload": case "OnEnemyShot": case "EnemyHit": case "Hit":
                    case "Order_PushAssault": case "Order_FollowFire": case "Fire": case "Suppress":
                    case "Covering": case "Gogogo": case "CoverMe":
                        intent = RaidIntent.Engage; mood = FacialMood.CombatFocus;
                        lip = LipEmotionKind.Tense; priority = 5; contact = false; break;
                    case "SquadCall": case "Going": case "GoForward": case "OnPosition": case "FollowMe": case "CmdrOrder":
                    case "Regroup": case "Spreadout": case "Order_EmergencyRegroup":
                    case "Order_MoveToPoint": case "Movement": case "Cmdr_Reload": case "Cmdr_JamOrEmpty":
                    case "Cmdr_LowMag": case "LowMag_Check": case "Cmdr_MapBriefing": case "Deploy":
                        intent = RaidIntent.Command; mood = FacialMood.AlertTense;
                        lip = LipEmotionKind.Tense; priority = 4; contact = false; break;
                    case "Rescue": case "Cmdr_HurtOrTrauma": case "Cmdr_StartHeal": case "Cmdr_ArmorBroken":
                    case "Ack_DollHealOrHurt": case "OnFriendlyDown": case "Mandown": case "Alone":
                    case "Cmd_NeedHelp": case "NeedHelp": case "Help": case "Sos": case "NeedMedkit":
                        intent = RaidIntent.Wounded; mood = FacialMood.AnxiousWorried;
                        lip = LipEmotionKind.Sad; priority = 6; contact = true; break;
                    case "Cmdr_StatusTired": case "Cmdr_Overweight": case "Overweight":
                    case "Apology_FriendlyFire": case "FriendlyFire_Apology": case "Cmd_NegativeOrBad":
                        intent = RaidIntent.Answer; mood = FacialMood.WarmConcern;
                        lip = LipEmotionKind.Neutral; contact = true; break;
                    case "Cmdr_EmptyBox3x": case "EmptyBox_3x": case "Negative": case "LootNothing":
                    case "BadWork": case "DontKnow": case "Repeat": case "LockedDoor":
                        intent = RaidIntent.Disagree; mood = FacialMood.WarmConcern;
                        lip = LipEmotionKind.Neutral; contact = true; break;
                    case "Dehydrated": case "Exhausted": case "Frozen":
                        intent = RaidIntent.Winded; mood = FacialMood.WeakExhausted;
                        lip = LipEmotionKind.Sad; exert = Mathf.Max(exert, .65f); break;
                    case "CheckHim": case "LootGeneric": case "LootContainer": case "LootWeapon":
                    case "OnLoot": case "LootBody": case "GoLoot": case "OpenDoor": case "StartHeal":
                        intent = RaidIntent.Inspect; mood = FacialMood.AlertTense;
                        lip = LipEmotionKind.Neutral; contact = false; break;
                    case "DollBanter": case "OnMutter": case "MumblePhrase":
                        intent = RaidIntent.Talk; mood = FacialMood.Neutral;
                        lip = LipEmotionKind.Neutral; contact = false; break;
                    case "NeedAmmo": case "NeedWeapon": case "NeedArmor": case "NeedSniper":
                    case "NeedFrag": case "Cmd_NeedSupply": case "OnYourOwn":
                        intent = RaidIntent.Question; mood = FacialMood.AlertTense;
                        lip = LipEmotionKind.Neutral; contact = true; break;
                    case "QuickAck": case "Roger": case "Ready": case "Clear": case "Cmd_CalloutClear":
                        intent = RaidIntent.Answer;
                        mood = FacialMood.FriendlySmile; lip = LipEmotionKind.Neutral; contact = true; break;
                    default:
                        if (name.StartsWith("Map_", StringComparison.Ordinal))
                        { intent = RaidIntent.Watch; mood = FacialMood.AlertTense; lip = LipEmotionKind.Neutral; }
                        else if (mood == FacialMood.PainBurst || mood == FacialMood.WeakExhausted) intent = RaidIntent.Wounded;
                        else if (mood == FacialMood.CombatFocus || mood == FacialMood.FierceProtect || mood == FacialMood.AngryFierce)
                            intent = RaidIntent.Engage;
                        else if (mood == FacialMood.ShockedHurt || mood == FacialMood.AlertTense) intent = RaidIntent.Warn;
                        else if (mood == FacialMood.Cheerful || mood == FacialMood.FriendlySmile) intent = RaidIntent.Answer;
                        break;
                }
                // Patrol is also the dispatch label for a personal conversation.
                // Only a verified quiet line may drop the listening sweep. Real gunfire,
                // a new sound, an assigned task or a physical lookout still owns gaze.
                if (spoken != null && cadence != null && spoken == cadence.Base && spoken.Actor == st.BoundCharId &&
                    FacialConfig.SpokenRaidFaces && name == "Patrol" && !spoken.Conflicting &&
                    !string.IsNullOrEmpty(path) && path.IndexOf("solo_duo/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (path.IndexOf("/whisper_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     spoken.First.Bright || spoken.First.Tone == LineTone.Doubt ||
                     spoken.First.Tone == LineTone.Concern || spoken.First.Tone == LineTone.Startle))
                {
                    intent = RaidIntent.Answer;
                    contact = true;
                    lip = LipEmotionKind.Neutral;
                    mood = FacialMood.Neutral;
                }
                if (spoken != null && spoken.Conflicting)
                {
                    // The playback audit found a different recorded utterance at this key.
                    // Never make a wrong tactical subtitle point the eyes the wrong way.
                    intent = RaidIntent.Listen; mood = FacialMood.Neutral;
                    contact = false; lip = LipEmotionKind.Neutral;
                }
                if (intent == RaidIntent.Warn || intent == RaidIntent.Engage)
                    tension = Mathf.Max(.56f, tension);
                else if (intent == RaidIntent.Listen || intent == RaidIntent.Watch || intent == RaidIntent.Command)
                    tension = Mathf.Max(.28f, tension);
            }
        }
    }
}
