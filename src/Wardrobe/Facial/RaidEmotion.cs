using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            bool nowFiring;
            float strainAt = -100, nearRiskAt = -100;
            float tearGoal;
            float pauseAt = -100;

            void ChooseReaction(ActorFacialState st, ref FacialMood mood, ref float strength, float now, float dt)
            {
                PrepareLine(st, now);
                bool member = ObserveSquad(st, now);
                bool ownHurt = now < st.PainUntil;
                bool vulnerable = critical || ownHurt;
                nowFiring = now - shot < .95f;
                underFire = aimed || nowFiring || heldBreath > .3f;
                forceGuard = member && now - commanderHit < 2.65f;
                bool direct = member && CommanderEvent.Down && witnessed && mainDistance <= 900f;
                bool helpingMain = member && CommanderEvent.Down && helperNow;
                bool heardThreat = now - report < .65f && reportPower > .63f;
                bool urgent = direct || helpingMain;
                bool newFight = now - impact < 1.1f && wound > .78f || heardThreat || nowFiring;
                if (underFire || newFight || running || forceGuard || urgent) lastUrgent = now;
                if (now - report < .55f && reportPower > .75f) nearRiskAt = report;
                if (now - impact < .32f && (concussion > .5f || wound > .92f)) strainAt = impact;
                if (member && now - recovery < 1.75f && (justHelped || highTrust)) lastRescueMark = recovery;

                reaction = Response.Plain; portrayal = NativeFaceTake.Rest;
                portrayalWeight = portrayalPhase = featureWeight = 0f;
                portrayalIndex = featureIndex = -1;
                closeAttention = false; cueLabel = null;
                checkFrom = now + 1; lookThrough = now;
                actAge = 0; actTail = 100;
                tearGoal = 0;
                restrictLids = underFire || vulnerable;
                var role = persona.Who;
                bool standing = member && !vulnerable;
                float crisisAge = now - followedAt;
                bool resumed = standing && !CommanderEvent.Down && now >= assistEnded && now - assistEnded < 4.85f;

                if (ownHurt)
                {
                    // Acute pain, an obstructed sightline and death outrank any personal cue.
                    if (bank.Has(NativeFaceTake.Flinch) && now - impact < .62f)
                        Act(Response.Impact, NativeFaceTake.Flinch, .69f, now - impact, ref mood, true);
                    mood = FacialMood.PainBurst;
                }
                else if (standing && attendingOther)
                {
                    cueLabel = "Helping";
                    checkFrom = now - .1f; lookThrough = now + .22f;
                    if (!underFire) Act(Response.Aid, NativeFaceTake.Observe, .79f, now - allyFell, ref mood, true);
                }
                else if (!critical && urgent && crisisAge >= 0)
                {
                    Distress(role, now, crisisAge, ref mood);
                }
                else if (standing && companionId != 0 && !CommanderEvent.Down && now - personalLoss < 4.4f &&
                         !underFire && !treating && !heardThreat &&
                         (role == "basti" || role == "dusevnyj" || role == "phaetusa"))
                {
                    float waited = now - personalLoss;
                    cueLabel = "FaelynnDown";
                    if (role == "phaetusa")
                        Act(Response.Distress, NativeFaceTake.Sad, .55f, waited, ref mood, true);
                    else
                    {
                        float drop = role == "basti" ? 1.79f : 1.28f;
                        tearGoal = (role == "basti" ? .7f : .87f) * Window(waited - .45f, drop, 1.3f, 1.17f);
                        Act(waited < drop ? Response.Distress : Response.Tears, NativeFaceTake.Sad,
                            .81f + .13f * inhale, waited, ref mood);
                    }
                }
                else if (standing && assigned)
                {
                    checkFrom = now - .1f; lookThrough = now + .25f;
                    cueLabel = "Helping";
                    if (!underFire)
                    {
                        var help = PersonalTake(role, "Helping");
                        Act(Response.Aid, help != NativeFaceTake.Rest ? help : NativeFaceTake.Sad,
                            treating ? .81f : .69f, Mathf.Max(0, now - allyFell), ref mood);
                    }
                }
                else if (resumed)
                {
                    Saved(st, role, now, now - assistEnded, ref mood);
                }
                else if (!critical && !urgent)
                {
                    OtherMoment(st, role, now, ref mood);
                }
                AttendToSpeech(st, now, ref mood);
                if (member && SpeakingAs(DirectionKey.Rim, now) && !underFire && !vulnerable &&
                    !urgent && !running && now - impact > 1.1f)
                {
                    float intensity = role == "faelynn" ? .46f : .39f;
                    tearGoal = Mathf.Max(tearGoal, intensity * Window(now - directionAt, .42f, 1.37f, 1.23f));
                }
                if (living != null) living.GuardSpeech(st, now, ref mood, ref strength);
                if (reaction != Response.Plain)
                    strength = Mathf.Max(strength, portrayalWeight);
                bool activeCry = reaction == Response.Tears;
                if (running && !treating) tearGoal *= .80f;
                if (underFire || vulnerable || reaction == Response.Defend) tearGoal = Mathf.Min(tearGoal, .26f);
                float damp = activeCry && persona.Who == "colphne" ? .29f : .40f;
                // Wet rim, drop, then a slower dry-down. Do not keep drawing off-screen.
                tears = Follow(tears, tearGoal, dt, damp, underFire ? .66f : 1.26f);
                if (tears < .008f && tearGoal == 0) tears = 0;
                UpdateEyeBeat(st, role, now, dt, urgent, resumed, vulnerable, heardThreat);
            }

            void Distress(string role, float now, float age, ref FacialMood mood)
            {
                var style = persona.Down;
                bool stern = style == AlarmStyle.Guard || style == AlarmStyle.Resolve;
                bool clinician = style == AlarmStyle.Medic;
                bool rushing = helperNow || treating;
                float notice = clinician ? .24f : stern ? .26f : style == AlarmStyle.Quiet ? .33f :
                    style == AlarmStyle.Shock ? .63f : .47f;
                // Keep a clear line of sight to the commander for the person treating them.
                // Covering members check back intermittently without tracking through walls.
                float period = clinician || rushing ? 1.75f : stern ? 3.45f : 2.68f;
                float check = Mathf.Repeat(age, period);
                if (rushing || age < .81f || check < (stern ? .43f : .91f))
                {
                    checkFrom = followedAt + .055f;
                    lookThrough = now + .16f;
                }
                cueLabel = "CommanderDown";
                bool canCry = style == AlarmStyle.Tearful && closeEnough && !attendingOther;
                float tearAge = now - tearAt;
                float hold = role == "colphne" ? .74f : role == "nemesisgnosis" ? 1.82f :
                    role == "charolic" ? 1.62f : role == "vector" ? 1.23f :
                    role == "suomi" ? 1.42f : 1.15f;
                if (highTrust || treating) hold *= .78f;
                bool danger = now - report < .48f && reportPower > .78f;
                if (canCry && tearAge > .42f)
                {
                    float pool = Ease((tearAge - .42f) / .42f);
                    float stream = Ease((tearAge - hold) / .74f);
                    float amount = role == "charolic" ? .57f : role == "nemesisgnosis" ? .74f :
                        role == "vector" ? .81f : role == "colphne" ? .95f : .79f;
                    float ease = 1 - .51f * Ease((tearAge - 5.8f) / 3.8f);
                    tearGoal = Mathf.Lerp(.34f * pool, amount, stream) * ease;
                    if (treating && tearAge > hold + .94f) tearGoal *= .83f;
                }
                if (underFire || danger && !rushing ||
                    role == "faelynn" && !treating && (age < .83f || now - report < .94f))
                {
                    Act(Response.Defend, NativeFaceTake.Resolve, stern || role == "faelynn" ? .88f : .63f, age, ref mood, underFire);
                    tearGoal = Mathf.Min(tearGoal, .27f);
                    if (underFire) mood = FacialMood.FierceProtect;
                    return;
                }
                if (age < notice && !treating)
                {
                    NativeFaceTake start = style == AlarmStyle.Quiet || clinician ? NativeFaceTake.Observe :
                        stern && !bank.Has(NativeFaceTake.Startle) ? NativeFaceTake.Resolve : NativeFaceTake.Startle;
                    Act(stern ? Response.Defend : clinician ? Response.Check : Response.Notice, start,
                        style == AlarmStyle.Quiet ? .58f : .92f, age, ref mood);
                    return;
                }
                if (canCry && tearAge >= hold && tearAge < hold + (treating ? 1.22f : 3.28f))
                {
                    // The complete crying face (Vector) and aggrieved face (Faelynn)
                    // move several regions at once. No independent jaw pose is added.
                    var selected = role == "faelynn" && bank.Has(NativeFaceTake.Grievance) ?
                        NativeFaceTake.Grievance : bank.Has(NativeFaceTake.Cry) ? NativeFaceTake.Cry : NativeFaceTake.Sad;
                    float peak = Window(tearAge - hold, .42f, .52f, 1.34f);
                    float amount = selected == NativeFaceTake.Cry ? .46f + peak * .20f :
                        selected == NativeFaceTake.Grievance ? .66f + peak * .18f : .83f + peak * .17f;
                    Act(Response.Tears, selected, amount, tearAge - hold, ref mood);
                    return;
                }
                if (rushing)
                {
                    cueLabel = "Helping";
                    var help = PersonalTake(role, "Helping");
                    bool attend = treating && (clinician || check < .76f);
                    var take = help != NativeFaceTake.Rest ? help : attend ?
                        NativeFaceTake.Observe : NativeFaceTake.Sad;
                    Act(Response.Aid, take, treating ? .90f : .75f, age - notice, ref mood);
                    return;
                }
                if (stern)
                {
                    if (style == AlarmStyle.Resolve && age < .71f)
                        Act(Response.Check, NativeFaceTake.Sad, .58f, age, ref mood);
                    else if (check < .44f && age > 2f)
                        Act(Response.Check, NativeFaceTake.Observe, .79f, check, ref mood, true);
                    else
                        Act(Response.Defend, NativeFaceTake.Resolve, .81f + .10f * inhale, age - notice, ref mood);
                    return;
                }
                if (clinician || style == AlarmStyle.Search && check > .78f)
                {
                    Act(Response.Check, NativeFaceTake.Observe, .88f, age, ref mood, true);
                    return;
                }
                var watch = style == AlarmStyle.Shock && age < 1.66f &&
                    bank.Has(NativeFaceTake.Fear) ? NativeFaceTake.Fear : NativeFaceTake.Sad;
                float concern = style == AlarmStyle.Quiet ? .51f : style == AlarmStyle.Search ? .64f :
                    style == AlarmStyle.Tearful ? .92f : .86f;
                float retake = .80f + .16f * (1 - Ease(check / .83f)) + .04f * inhale;
                Act(Response.Distress, watch, concern * retake, age - notice, ref mood);
            }

            void Saved(ActorFacialState st, string role, float now, float age, ref FacialMood mood)
            {
                cueLabel = "CommanderSafe";
                bool handsOn = st.BodyId == CommanderEvent.Helper || helpedAt >= followedAt;
                if (underFire || now - report < .50f && reportPower > .71f)
                {
                    Act(Response.Defend, NativeFaceTake.Resolve, .71f, age, ref mood, true);
                    return;
                }
                float verify = persona.Safe == SafeStyle.Check ? 1.12f :
                    persona.Safe == SafeStyle.Stern ? .91f : handsOn ? .74f : .56f;
                checkFrom = assistEnded; lookThrough = assistEnded + verify + (handsOn ? 1.9f : .74f);
                float outTime = handsOn ? 4.73f : 3.53f;
                if (role == "groza" && closeEnough && highTrust && (handsOn || assistEnded - followedAt > 3f))
                    tearGoal = .43f * Window(age, .72f, .55f, 1.63f);
                if (age < verify)
                {
                    Act(Response.Return, NativeFaceTake.Sad, .78f - .36f * Ease(age / verify), age, ref mood);
                    mood = FacialMood.WarmConcern;
                    return;
                }
                if (age >= outTime) return;
                if (now >= listenerTime && now < listenerEnd && listenerCue == "Praise_DollRescueSave" &&
                    PersonalTake(role, listenerCue) == NativeFaceTake.Happy)
                {
                    cueLabel = "Praise_DollRescueSave";
                    Act(Response.Breathe, NativeFaceTake.Happy, .71f, now - listenerTime, ref mood, false, listenerEnd - now);
                    return;
                }
                float t = age - verify;
                float fade = Ease((outTime - age) / .87f);
                float pulse = Window(t, .54f, .45f, 1.9f);
                NativeFaceTake take;
                float strength;
                switch (persona.Safe)
                {
                    case SafeStyle.Check:
                        take = t < .69f ? NativeFaceTake.Observe : NativeFaceTake.Relief;
                        strength = t < .69f ? .63f : .37f + .12f * pulse; break;
                    case SafeStyle.Stern:
                        take = t < 1.12f ? NativeFaceTake.Angry : NativeFaceTake.Relax;
                        strength = t < 1.12f ? .53f : .74f; break;
                    case SafeStyle.Shy:
                        take = NativeFaceTake.Shy; strength = .55f + .24f * pulse; break;
                    case SafeStyle.Cheer:
                        take = NativeFaceTake.Happy; strength = .64f + .26f * pulse; break;
                    case SafeStyle.Warm:
                        take = NativeFaceTake.Happy; strength = .40f + .22f * pulse; break;
                    default:
                        take = NativeFaceTake.Relief; strength = .52f + .18f * pulse; break;
                }
                Act(Response.Breathe, take, fade * strength, t, ref mood, false, outTime - age);
            }

            void OtherMoment(ActorFacialState st, string role, float now, ref FacialMood mood)
            {
                bool danger = now - impact < .96f || now - report < .64f && reportPower > .56f;
                if (TrySpokenAct(st, now, danger, ref mood)) return;
                if (spoken != null && spoken.Conflicting) return;
                if (PlaySpokenDirection(role, now, danger, ref mood)) return;
                if (!underFire && !danger && !forceGuard && now - reachedExit < 4.6f && now - allyFell > 4f)
                {
                    cueLabel = "Exfil";
                    var ending = PersonalTake(role, "Exfil_Final5s");
                    if (ending == NativeFaceTake.Rest) ending = bank.Has(NativeFaceTake.Relief)
                        ? NativeFaceTake.Relief : NativeFaceTake.Happy;
                    Act(Response.Victory, ending, .81f, now - reachedExit, ref mood, false, 4.6f - (now - reachedExit));
                    return;
                }
                if (forceGuard)
                {
                    checkFrom = commanderHit; lookThrough = commanderHit + .57f;
                }
                var personal = FindMoment(st, now);
                if (personal != NativeFaceTake.Rest)
                {
                    bool gentle = personal == NativeFaceTake.Happy || personal == NativeFaceTake.Shy || personal == NativeFaceTake.Relax;
                    bool precision = cueLabel == "Scoped" || cueLabel == "BreathLock";
                    bool watch = personal == NativeFaceTake.Observe;
                    if (gentle && (danger || underFire || running || now - impact < 2f || now - allyFell < 3.8f ||
                        forceGuard || mood == FacialMood.AnxiousWorried || mood == FacialMood.FierceProtect)) return;
                    if (underFire && !precision && !watch && personal != NativeFaceTake.Angry) return;
                    if (cueLabel == "Contact" && !FacialConfig.EyeGazeEnabled) return;
                    float pulse = Window(actAge, .17f, .44f, 1.4f);
                    float gain = precision ? .67f : cueLabel == "Contact" ? .48f + .21f * pulse :
                        (gentle ? .69f : .74f) + .19f * pulse;
                    gain *= Ease(actTail / .39f);
                    Act(precision ? Response.Ready : gentle ? Response.Courtesy : Response.Voice,
                        personal, gain, actAge, ref mood, underFire || watch, actTail);
                    return;
                }
                if (underFire)
                {
                    if (heat > .65f || (now - shot < .55f && (forceGuard || now - report < 1.55f)))
                    {
                        cueLabel = "UnderFire";
                        Act(Response.Defend, NativeFaceTake.Resolve, .62f + .20f * heat,
                            Mathf.Max(0, now - burstAt), ref mood, true);
                    }
                    return;
                }
                if (danger && now - impact >= .86f && now - nearRiskAt < .57f && bank.Has(NativeFaceTake.Startle))
                {
                    cueLabel = "NearShot";
                    Act(Response.Alert, NativeFaceTake.Startle, .62f, now - nearRiskAt, ref mood, true);
                }
                else if (!danger && (now - lastClutch < 3.2f || now - phrase < 3.2f &&
                    (key == "Exfil_Final5s" || key == "Exfil" || key == "CoopKill" || key == "KillStreak_5")) &&
                    !running && now - impact > 2.5f && now - shot > 1.5f && now - allyFell > 4f &&
                    !forceGuard && mood != FacialMood.AnxiousWorried)
                {
                    cueLabel = "SafeReturn";
                    float age = Mathf.Min(now - lastClutch, now - phrase);
                    Act(Response.Victory, bank.Has(NativeFaceTake.Relief) ? NativeFaceTake.Relief : NativeFaceTake.Happy,
                        .85f, age, ref mood, false, 3.2f - age);
                }
            }
        }
    }
}
