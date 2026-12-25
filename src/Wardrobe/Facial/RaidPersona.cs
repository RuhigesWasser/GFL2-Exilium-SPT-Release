using System;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        enum AlarmStyle : byte { Tearful, Distressed, Search, Guard, Resolve, Quiet, Medic, Shock }
        enum SafeStyle : byte { Warm, Shy, Relief, Check, Stern, Cheer }
        enum Response : byte { Plain, Notice, Distress, Check, Defend, Aid, Tears, Return, Breathe, Voice, Courtesy, Impact, Victory, Alert, Ready }
        sealed class Persona
        {
            internal readonly string Who;
            internal readonly AlarmStyle Down;
            internal readonly SafeStyle Safe;
            internal Persona(string who, AlarmStyle down, SafeStyle safe) { Who = who; Down = down; Safe = safe; }
        }

        // The choice determines her behaviour. The active renderer determines which
        // authored clips are present. Two evolutions may wear the very same outfit.
        private sealed partial class RaidPerformance
        {
            Persona persona;
            string boundRole, previousRole;
            SkinnedMeshRenderer boundFace;
            RaidSignatureEyes signatureEyes;
            byte[] oralRange;
            float[] excerpt;
            int cryShape, grievanceShape, confidentShape, featureShape;
            internal Response reaction;
            internal NativeFaceTake portrayal;
            internal float portrayalWeight, portrayalPhase, tears, reveal, redLevel;
            internal int portrayalIndex = -1;
            internal string cueLabel;
            float actAge, actTail, lastUrgent = -100;
            float switchedAt = -100, meaningfulUntil = -100, rescueLineUntil = -100;
            float lastClutch = -100, lastRescueMark = -100;
            bool closeAttention, forceGuard, restrictLids, underFire;
            int featureIndex = -1;
            float featureWeight;

            internal void UnbindCharacter()
            {
                if (persona == null && signatureEyes == null && ReferenceEquals(boundFace, null)) return;
                ReleaseLiving();
                signatureEyes?.Reset();
                signatureEyes = null; persona = null; boundRole = null; boundFace = null;
                knownSequence = -1; witnessed = closeEnough = hasPatient = false; trustAt = 0;
                tears = reveal = redLevel = 0; portrayalWeight = featureWeight = 0; portrayalIndex = -1;
                lookThrough = -100; reaction = Response.Plain; featureIndex = -1; cueLabel = null;
                excerpt = null; oralRange = null;
                storyLeft = storyRight = 0; storyName = null; lastWink = lastYawn = -100;
                ClearEyeBeat();
            }

            void BindCharacter(ActorFacialState st, SkinnedMeshRenderer face)
            {
                if (male || !FacialConfig.PersonalRaidFaces || !Rendering.RaidWorldReady.IsBattleRaid ||
                    st.IsPortrait || String.IsNullOrEmpty(st.BoundCharId))
                {
                    UnbindCharacter();
                    return;
                }
                if (ReferenceEquals(face, boundFace) && st.BoundCharId == boundRole) return;
                if (previousRole != null && previousRole != st.BoundCharId)
                {
                    // Never hand an expression from one identity to the next.
                    listenerTime = sceneTime = allyFell = commanderHit = noticeTime = -100;
                    if (voiceOwner != st.BoundCharId)
                    {
                        if (FacialConfig.SpokenRaidFaces && voiceOwner != null)
                        {
                            StopSpeech(st, Time.unscaledTime);
                            st.SmoothedLipOpen = voiced = talk = priorVoice = shortLevel = lineLift = 0;
                        }
                        lineAction = DirectionKey.None; meaningfulUntil = rescueLineUntil = directionEnd = -100;
                        spoken = null; partActive = partApplied = false;
                    }
                    winkAt = lastSpokenWink = -100;
                    lastRescueMark = lastClutch = pauseAt = followedAt = -100;
                    if (spoken == null) switchedAt = -100;
                    helpedAt = assistEnded = tearAt = -100;
                    stillInSight = nextPatient = 0; attentionTarget = companionId = 0;
                    personalLoss = reachedExit = apologyAt = -100;
                    listenerCue = sceneCue = null;
                    evaluated = gazeFrame = -1;
                    lastVisible = lastEye = -90;
                }
                UnbindCharacter();
                boundFace = face; previousRole = boundRole = st.BoundCharId;
                persona = Direction(boundRole);
                if (persona == null) return;
                excerpt = new float[bank.Names.Length]; oralRange = SpeechRange(bank.Model);
                if (oralRange == null || oralRange.Length != excerpt.Length * 2)
                {
                    UnbindCharacter();
                    return;
                }
                BindLiving();
                cryShape = Array.IndexOf(bank.Names, "Eyes_kuqi");
                confidentShape = Array.IndexOf(bank.Names, "Eyes_zixin");
                grievanceShape = Array.IndexOf(bank.Names, "Special_Grievance");
                string shape;
                switch (persona.Who)
                {
                    case "mishty": shape = "Eyes_miyan"; break;
                    case "robella": shape = "Mouth_Teeth_Gnash"; break;
                    case "cheeta": shape = "Mouth_Pout"; break;
                    case "loreley": shape = "Mouth_YaoChun"; break;
                    case "springfield": shape = "Mouth_Sad2"; break;
                    case "faelynn": shape = "Special_Frown"; break;
                    case "harpsy": shape = "c_Harpsy_dorm_sad"; break;
                    default: shape = null; break;
                }
                featureShape = shape == null ? -1 : Array.IndexOf(bank.Names, shape);
            }

            string spokenRole;
            DirectionKey lineAction;
            NativeFaceTake lineTake;
            float directionAt = -100, directionEnd = -100;
            bool SpeakingAs(DirectionKey key, float now)
                => persona != null && lineAction == key && persona.Who == spokenRole && now >= directionAt && now < directionEnd;

            void SignatureLine(string name, string path, float now, float end, ActorFacialState speaker = null)
            {
                // Line selection occurs at the audio callback, not on every visible frame.
                // An identical scene label may have opposite meanings in different takes.
                var token = String.IsNullOrEmpty(path) ? "" : path.Replace('\\', '/').ToLowerInvariant();
                if (token.StartsWith("audio/", StringComparison.Ordinal)) token = token.Substring(6);
                lineAction = ReadLine(token, out spokenRole, out lineTake);
                if (speaker != null && lineAction != DirectionKey.None &&
                    speaker.BoundCharId != "gfl2." + spokenRole + ".cn29186")
                    lineAction = DirectionKey.None;
                if (speaker != null && FacialConfig.SpokenRaidFaces && Rendering.RaidWorldReady.IsBattleRaid)
                {
                    meaningfulUntil = rescueLineUntil = -100;
                    lastWink = lastYawn = -100;
                }
                directionAt = now; directionEnd = end;
                if (lineAction == DirectionKey.Open) { meaningfulUntil = end; switchedAt = now; }
                else if (lineAction == DirectionKey.Half) rescueLineUntil = end;
                else if (lineAction == DirectionKey.Closed) meaningfulUntil = rescueLineUntil = -100;
                SelectLine(speaker, token, now, end);
                if (name == "Clutch_Survival" || name == "Cmdr_ClutchSurvival") lastClutch = now;
            }

            static string Alias(string cue)
            {
                if (cue != null && cue.StartsWith("Map_", StringComparison.Ordinal)) return "Cmdr_MapBriefing";
                switch (cue)
                {
                    case "ProtectCmdr": return "Protect_Commander";
                    case "LookoutWatch": return "Idle_LookoutWatch";
                    case "Cmdr_NightNVG": return "Cmdr_NightNvg";
                    case "Exfil": return "Exfil_Final5s";
                    case "Loot_Gold": return "Cmdr_LootGold";
                    case "Loot_Tech": return "Cmdr_LootTech";
                    case "Loot_Med": return "Cmdr_LootMed";
                    case "Loot_Food": case "Loot_Booze": return "Cmdr_LootFoodBooze";
                    case "LowMag_Check": return "Cmdr_LowMag";
                    case "EmptyBox_3x": return "Cmdr_EmptyBox3x";
                    case "Exfil_Final5s": return "Cmdr_ExfilFinal5s";
                    case "Weather_RainFog": return "Cmdr_WeatherRainFog";
                    case "Night_NVG": return "Cmdr_NightNvg";
                    case "Clutch_Survival": return "Cmdr_ClutchSurvival";
                    case "Overweight": return "Cmdr_Overweight";
                    case "KillStreak_5": case "LongHeadshot": return "Cmdr_KillHighlight";
                    case "OnFriendlyDown": case "Mandown": return "AllyDown";
                    case "OnWeaponJammed": case "WeaponBroken": return "Jam";
                    default: return cue;
                }
            }

            // No polling of the voice library or asset files during rendering.
            // Physical cues only exist while the monitored operation is taking place.
            NativeFaceTake MatchCue(string name, float start, float end, float now)
            {
                if (String.IsNullOrEmpty(name) || now < start || now >= end) return NativeFaceTake.Rest;
                var kind = PersonalTake(persona.Who, name);
                if (kind == NativeFaceTake.Rest)
                {
                    name = Alias(name);
                    kind = PersonalTake(persona.Who, name);
                }
                if (kind != NativeFaceTake.Rest)
                {
                    actAge = now - start;
                    actTail = end - now;
                    cueLabel = name;
                }
                return kind;
            }
            NativeFaceTake FindMoment(ActorFacialState st, float now)
            {
                const NativeFaceTake none = NativeFaceTake.Rest;
                NativeFaceTake take;
                if (now - allyFell < 3.1f && (take = MatchCue("AllyDown", allyFell, allyFell + 3.1f, now)) != none) return take;
                if (now - commanderHit < 2.7f && (take = MatchCue("Protect_Commander", commanderHit, commanderHit + 2.7f, now)) != none) return take;
                if (now - malfunction < 1.8f && (take = MatchCue("Jam", malfunction, malfunction + 1.8f, now)) != none) return take;
                if (aimed && scope && now - equipAt > .18f)
                {
                    if (heldBreath > .45f && (take = MatchCue("BreathLock", equipAt, now + 1, now)) != none) return take;
                    if ((take = MatchCue("Scoped", equipAt, now + 1, now)) != none) return take;
                }
                if (now - report < 1.12f && reportPower > .50f &&
                    (take = MatchCue("NearShot", report, report + 1.12f, now)) != none) return take;
                if ((take = MatchCue(key, phrase, Mathf.Min(phrase + 5.5f, phraseEnd + .40f), now)) != none) return take;
                if (st.IsFriendly && !st.IsLocal && (take = MatchCue(listenerCue, listenerTime + .13f, listenerEnd, now)) != none) return take;
                if ((take = MatchCue(sceneCue, sceneTime, sceneTime + 2.65f, now)) != none) return take;
                if (isBag && (take = MatchCue("Bag_Open", bagAt, bagAt + 3.4f, now)) != none) return take;
                if (now < contactUntil && look == LookReason.Contact &&
                    (take = MatchCue("Contact", acknowledge + .1f, contactUntil, now)) != none) return take;
                if (now - afterRun < 2.55f && exert > .20f &&
                    (take = MatchCue("AfterRun", afterRun, afterRun + 2.55f, now)) != none) return take;
                return none;
            }

            NativeFaceTake Supported(NativeFaceTake preferred)
            {
                if (bank.Has(preferred)) return preferred;
                switch (preferred)
                {
                    case NativeFaceTake.Cry: case NativeFaceTake.Grievance:
                    case NativeFaceTake.Fear: case NativeFaceTake.Flinch: return NativeFaceTake.Sad;
                    case NativeFaceTake.Shy: case NativeFaceTake.Relief: return NativeFaceTake.Happy;
                    case NativeFaceTake.Resolve: return NativeFaceTake.Angry;
                    case NativeFaceTake.Surprise: case NativeFaceTake.Startle:
                        if (bank.Has(NativeFaceTake.Startle)) return NativeFaceTake.Startle;
                        if (bank.Has(NativeFaceTake.Surprise)) return NativeFaceTake.Surprise;
                        if (bank.Has(NativeFaceTake.Fear)) return NativeFaceTake.Fear;
                        if (bank.Has(NativeFaceTake.Confused)) return NativeFaceTake.Confused;
                        return NativeFaceTake.Sad;
                    case NativeFaceTake.Confused:
                        if (bank.Has(NativeFaceTake.Surprise)) return NativeFaceTake.Surprise;
                        return NativeFaceTake.Sad;
                    case NativeFaceTake.Observe:
                        // Only the focused brow and eyes of her own take are used.
                        return NativeFaceTake.Angry;
                    case NativeFaceTake.Relax: return bank.Has(NativeFaceTake.Relief) ? NativeFaceTake.Relief : NativeFaceTake.Rest;
                    default: return NativeFaceTake.Rest;
                }
            }

            void Act(Response mode, NativeFaceTake requested, float gain, float age, ref FacialMood mood,
                bool eyesOnly = false, float remain = 100f)
            {
                var available = Supported(requested);
                if (!bank.Has(available)) return;
                reaction = mode; portrayal = available;
                closeAttention = eyesOnly || requested == NativeFaceTake.Observe;
                bool lowered = (available == NativeFaceTake.Sad && requested != NativeFaceTake.Sad);
                float scale = lowered && requested != NativeFaceTake.Cry && requested != NativeFaceTake.Grievance ? .75f : 1;
                if (requested == NativeFaceTake.Observe && available == NativeFaceTake.Angry) scale = .46f;
                if (requested == NativeFaceTake.Confused && available == NativeFaceTake.Sad) scale = .54f;
                if (requested == NativeFaceTake.Relax && available == NativeFaceTake.Rest) scale = .66f;
                portrayalWeight = Sat(gain * scale);
                actAge = Mathf.Max(0, age);
                actTail = Mathf.Max(0, remain);
                if (eyesOnly && (aimed || nowFiring)) return;
                if (mode == Response.Tears || mode == Response.Distress || mode == Response.Aid)
                    mood = FacialMood.AnxiousWorried;
                else if (mode == Response.Notice) mood = FacialMood.ShockedHurt;
                else if (mode == Response.Defend) mood = FacialMood.FierceProtect;
                else if (requested == NativeFaceTake.Shy) mood = FacialMood.ShyWarm;
                else if (requested == NativeFaceTake.Happy || requested == NativeFaceTake.Relief) mood = FacialMood.FriendlySmile;
                else if (requested == NativeFaceTake.Angry || requested == NativeFaceTake.Resolve) mood = FacialMood.AngryFierce;
                else if (requested == NativeFaceTake.Sad || requested == NativeFaceTake.Grievance) mood = FacialMood.WarmConcern;
                else if (requested == NativeFaceTake.Observe) mood = FacialMood.AlertTense;
                else if (requested == NativeFaceTake.Relax && available == NativeFaceTake.Rest) mood = FacialMood.Neutral;
            }
        }
    }
}
