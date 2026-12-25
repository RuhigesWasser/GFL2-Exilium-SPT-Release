using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            float openAt = -100f, openUntil = -100f, guardUntil = -100f;
            float lastReveal = -100f;
            bool tenderLook, wasSerious, partialLook;
            internal int eyeIndex = -1;
            internal float eyePhase, apertureMM, separationMM;

            void ClearEyeBeat()
            {
                openAt = openUntil = guardUntil = lastReveal = -100f;
                nearRiskAt = strainAt = lastUrgent = -100f;
                tenderLook = wasSerious = partialLook = false;
                eyeIndex = -1;
            }

            void UpdateEyeBeat(ActorFacialState st, string role, float now, float dt,
                bool rescue, bool saved, bool vulnerable, bool heardThreat)
            {
                if (role == "faelynn")
                {
                    // Her left eye has separate blue and red bones. The original fire
                    // and battle idle switch to red, the barracks idle restores blue.
                    bool spokenGuard = reaction == Response.Defend && lineTake == NativeFaceTake.Angry &&
                        spokenRole == role && now < directionEnd;
                    bool heardGuard = cueLabel == "Protect_Commander" || cueLabel == "Cmdr_HurtOrTrauma";
                    bool threat = !critical && (rescue || forceGuard || spokenGuard || heardGuard || underFire || heardThreat ||
                        now - strainAt < .63f || now - nearRiskAt < .72f ||
                        now - phrase < 2.15f && (key == "Protect_Commander" || key == "ProtectCmdr" ||
                                               key == "Cmd_CoverMe" || key == "OnFirstContact"));
                    if (saved && now - assistEnded < .25f)
                        guardUntil = Mathf.Min(guardUntil, assistEnded + .34f);
                    if (threat) guardUntil = now + (rescue || underFire ? .84f : .53f);
                    redLevel = now < guardUntil && !critical ? 1 : 0;
                    return;
                }
                if (!protectedEyes || role != "koleda") return;
                // A normal scope, single shot, reload or fright does not open her eyes.
                // A confirmed rescue, explicit spoken cue or a major hit followed by
                // engagement uses her own UltraSkill. A quiet look is a separate clip.
                bool explicitLine = now < meaningfulUntil && now >= switchedAt;
                bool counter = now - strainAt < 2.15f && (aimed && heldBreath > .3f || heat > .51f) &&
                    !vulnerable;
                bool protect = !critical && (rescue || forceGuard && (now - commanderHit < .85f || underFire) ||
                        cueLabel == "Protect_Commander" && actAge < 1.87f &&
                        spoken == null);
                bool serious = protect || explicitLine || counter;
                bool halfCue = now < rescueLineUntil && (spoken == null ||
                    now >= directionAt + spoken.EyeDelay);
                if (serious && bank.Has(NativeFaceTake.Resolve))
                {
                    if (tenderLook || (!wasSerious && now - openUntil > .31f))
                    {
                        openAt = now;
                        if (rescue && !tenderLook) openAt = Mathf.Min(now, followedAt);
                        lastReveal = now;
                    }
                    tenderLook = partialLook = false;
                    openUntil = Mathf.Max(openUntil, now + (explicitLine ? .34f : .84f));
                }
                else if (!underFire && !vulnerable && !running && !wasSerious && now > openUntil &&
                         now - lastReveal > 4.6f && bank.Has(NativeFaceTake.Rare) &&
                         (halfCue || highTrust && (now - lastRescueMark < .75f ||
                            saved && st.BodyId == CommanderEvent.Helper && now - assistEnded < 1.2f)))
                {
                    openAt = lastReveal = now; tenderLook = true;
                    partialLook = halfCue;
                    openUntil = now + bank.Take(NativeFaceTake.Rare).Seconds;
                }
                wasSerious = serious;
                if (critical || (tenderLook && underFire) || (!protect && SpeakingAs(DirectionKey.Closed, now))) openUntil = Mathf.Min(openUntil, now);
                float desired = now < openUntil && now >= openAt ? (partialLook ? .46f : 1f) : 0;
                reveal = Follow(reveal, desired, dt, .058f, .182f);
                if (desired == 0f && reveal < .002f) reveal = 0f;
            }

            // Return a source frame, not a generated pose. Long sequences are
            // sampled at their own rate. Short one-shot excerpts never wrap back
            // to the onset in the middle of a held expression.
            void ReadPerformance(float age, float remain)
            {
                var t = bank.Take(portrayal);
                if (t == null || portrayalWeight <= .001f) return;
                Array.Clear(excerpt, 0, excerpt.Length);
                int block = (int)portrayal * 3;
                var head = bank.Clips[block]; var tail = bank.Clips[block + 2];
                float rise = reaction == Response.Notice || reaction == Response.Defend || reaction == Response.Impact ? .34f :
                    reaction == Response.Tears ? .60f : .72f;
                bool breathe = living != null && !underFire && !critical && !restrictLids && !partApplied &&
                    (portrayal == NativeFaceTake.Shy || portrayal == NativeFaceTake.Happy ||
                    portrayal == NativeFaceTake.Sad && reaction == Response.Distress);
                float intro = head == null ? 0f : breathe ? head.Seconds : Mathf.Min(head.Seconds, rise);
                float end = tail == null ? 0f : Mathf.Min(.46f, tail.Seconds);
                if (partApplied)
                {
                    float span = Mathf.Max(.04f, partEnd - partStart);
                    intro = Mathf.Min(intro, span * .28f);
                    end = Mathf.Min(end, span * .19f);
                }
                if (intro > 0 && age < intro)
                {
                    portrayalIndex = block;
                    portrayalPhase = Sat(age / intro);
                }
                else if (end > 0 && remain < end)
                {
                    portrayalIndex = block + 2;
                    portrayalPhase = Sat(1f - remain / end);
                }
                else
                {
                    portrayalIndex = block + 1;
                    float phase = Mathf.Max(0, age - intro) / Mathf.Max(.0333f, t.Seconds);
                    if (portrayal < NativeFaceTake.Cry || portrayal == NativeFaceTake.Fear)
                        portrayalPhase = Mathf.Repeat(phase, 1f);
                    else portrayalPhase = Sat(phase);
                }
                bank.Clips[portrayalIndex].Add(portrayalPhase, 1, excerpt);
                float w = portrayalWeight;
                if (reaction == Response.Check || reaction == Response.Aid || reaction == Response.Defend ||
                    reaction == Response.Tears || reaction == Response.Distress) w *= .95f + .05f * inhale;
                float sharp = (reaction == Response.Notice || reaction == Response.Impact) ? .054f : .13f;
                float factor = Ease((age + .045f) / sharp);
                for (int i = 0; i < excerpt.Length; ++i)
                {
                    bool lip = schema.IsMouthChannel[i];
                    if (lip && closeAttention) continue;
                    bool lid = schema.IsEyelidChannel[i];
                    if (lid && protectedEyes) continue;
                    float strength = w * factor;
                    float v = excerpt[i];
                    if (lip)
                    {
                        // A strong feeling should not replace the words she is saying.
                        strength *= Mathf.Lerp(1, .19f, talk);
                        if (oralRange[i] >= 68) v *= 1 - .74f * talk;
                    }
                    if (lid)
                    {
                        float ceiling = restrictLids ? 13f : reaction == Response.Aid ? 32f : 90f;
                        if (remain > .55f && age > .79f && reaction != Response.Tears)
                            ceiling = Mathf.Min(ceiling, 48f + 14f * lineLift);
                        v = Mathf.Min(v, ceiling);
                    }
                    target[i] = Mathf.LerpUnclamped(target[i], v, strength);
                }
            }

            void NativeFeature(float now)
            {
                if (featureShape < 0 || critical || now - impact < .57f) return;
                float level = 0;
                switch (persona.Who)
                {
                    case "mishty":
                        // Lobby_MishtySSR01_Rest, the eye channel only. Never use
                        // Mouth_Sleep to simulate a yawn while under fire.
                        if (reaction == Response.Plain && !underFire && !running && !isBag && now > heardEnd &&
                            now > phraseEnd && now > taskEnd && atRest > .53f && now - lastUrgent > 3.2f)
                        {
                            if (pauseAt < 0) pauseAt = now;
                            float phase = Mathf.Repeat(now - pauseAt, 8.75f);
                            level = .49f * Window(phase - .75f, .83f, 1.45f, .96f);
                        }
                        else pauseAt = -100;
                        break;
                    case "faelynn":
                        if (redLevel > .5f && (reaction == Response.Defend || forceGuard))
                            level = .40f * (1 - .32f * talk);
                        break;
                    case "cheeta":
                        if (!underFire && (cueLabel == "Jam" || cueLabel == "Cmd_NegativeOrBad"))
                            level = .56f * Window(actAge, .25f, .32f, .45f);
                        break;
                    case "loreley":
                        if (!underFire && (reaction == Response.Distress || reaction == Response.Aid))
                            level = .40f * Window(now - followedAt, .24f, .50f, .77f);
                        break;
                    case "robella":
                        if (reaction == Response.Defend || reaction == Response.Distress || cueLabel == "Cmdr_ArmorBroken")
                            level = .53f * Window(actAge, .17f, .48f, .79f);
                        break;
                    case "harpsy":
                        if (reaction == Response.Distress || reaction == Response.Aid)
                            level = .47f * Window(now - followedAt, .37f, 1.45f, .83f);
                        break;
                    case "springfield":
                        if (reaction == Response.Breathe || reaction == Response.Courtesy)
                            level = .31f * Window(actAge, .29f, .42f, .73f);
                        break;
                }
                if (schema.IsMouthChannel[featureShape]) level *= 1 - talk;
                if (level < .002f) return;
                featureWeight = level;
                featureIndex = featureShape;
                if (schema.IsMouthChannel[featureShape])
                {
                    for (int i = 0; i < target.Length; i++) if (schema.IsMouthChannel[i]) target[i] *= 1 - level;
                }
                else if (persona.Who == "mishty")
                {
                    for (int i = 0; i < target.Length; i++) if (schema.IsEyelidChannel[i]) target[i] *= 1 - level;
                }
                target[featureShape] = Mathf.Max(target[featureShape], level * 100f);
            }

            void SampleKoleda(float now)
            {
                eyeIndex = -1;
                if (reveal <= 0 || !protectedEyes || persona.Who != "koleda") return;
                NativeFaceTake which = tenderLook ? NativeFaceTake.Rare : NativeFaceTake.Resolve;
                var nativeEye = bank.Take(which);
                if (nativeEye == null) return;
                eyeIndex = (int)which * 3 + 1;
                float age = Mathf.Max(0, now - openAt);
                eyePhase = Sat(age / nativeEye.Seconds);
                // Her neutral upper + lower lid weights can exceed a complete blink.
                // A linear 46% mix was still shut on both costumes. For the spoken
                // half-open reference alone, allow for that extra closure before
                // blending her original Camera_Look lids. Keep brow and gaze unchanged.
                float lidBlend = reveal;
                if (partialLook && tenderLook && spoken != null && lineAction == DirectionKey.Half)
                {
                    float shut = Read(neutral, FacialSlot.EyeCloseUpL) + Read(neutral, FacialSlot.EyeCloseDownL);
                    float extra = Mathf.Clamp(1f - schema.SafeMaxBlinkWeight / Mathf.Max(1f, shut), 0f, .43f);
                    lidBlend += extra * (1f - reveal) * .92f * Ease(reveal / .46f);
                }
                for (int i = 0; i < target.Length; i++)
                {
                    if (schema.IsMouthChannel[i]) continue;
                    float v = nativeEye.Channel(i, eyePhase);
                    float weight = schema.IsEyelidChannel[i] ? lidBlend : reveal * (tenderLook ? .71f : .84f);
                    target[i] = Mathf.LerpUnclamped(schema.IsEyelidChannel[i] ? neutral[i] : target[i], v, weight);
                }
            }

            void PerformReaction(ActorFacialState st, float now)
            {
                if (portrayalWeight > 0 && (living == null || !living.active &&
                    !(living.releaseLine && (reaction == Response.Courtesy || reaction == Response.Victory ||
                      reaction == Response.Voice || reaction == Response.Ready))))
                    ReadPerformance(actAge, actTail);
                NativeFeature(now);
                StoryGesture(st, now);
                LineGesture(now);
                SampleKoleda(now);
                // Limit the share of the complete pose. The remainder stays available
                // for the jaw and the eyelid reflex, in particular on speech onsets.
                if (cryShape >= 0) target[cryShape] = Mathf.Min(target[cryShape],
                    (restrictLids ? 8f : 63f) * (1 - talk * .82f));
                if (grievanceShape >= 0) target[grievanceShape] = Mathf.Min(target[grievanceShape],
                    (restrictLids ? 12f : 78f) * (1 - talk * .78f));
                if (persona.Who == "zhaohui")
                {
                    for (int i = 0; i < target.Length; ++i)
                        if (!schema.IsEyelidChannel[i])
                            target[i] = Mathf.LerpUnclamped(neutral[i], target[i], schema.IsMouthChannel[i] ? .48f : .54f);
                }
            }

            // Per-mesh displacement bounds separate mouth corners from an actual
            // opening. Closed corners and speech survive an emotional upper face.
            void CheckAperture(ActorFacialState st, FacialMood mood)
            {
                bool limited = persona.Who == "zhaohui";
                bool serious = reaction == Response.Distress || reaction == Response.Tears ||
                    reaction == Response.Notice || reaction == Response.Check || reaction == Response.Aid ||
                    reaction == Response.Return || FastState(mood) || mood == FacialMood.ShockedHurt ||
                    mood == FacialMood.PainBurst || mood == FacialMood.AnxiousWorried;
                float scale = Mathf.Clamp(bank.Aperture, 9f, 24f);
                float openLimit = limited ? 2.1f : serious ? Mathf.Min(5.35f, scale * .34f) : Mathf.Min(7.05f, scale * .49f);
                float voice = Mathf.Clamp01(st.SmoothedLipOpen * 1.42f);
                openLimit = Mathf.Lerp(openLimit, limited ? 5.1f : Mathf.Min(14.65f, scale * .84f), voice);
                float opening = 0;
                for (int i = 0; i < final.Length; i++)
                {
                    int mm = oralRange[i];
                    if (mm < 62 && i != cryShape && i != grievanceShape && i != confidentShape) continue;
                    opening += final[i] * mm * .001f;
                }
                if (opening > openLimit)
                {
                    float f = openLimit / opening;
                    for (int i = 0; i < final.Length; ++i)
                        if (oralRange[i] >= 62 || i == cryShape || i == grievanceShape || i == confidentShape)
                            final[i] *= f;
                    opening = openLimit;
                }
                apertureMM = opening;
                // Some smile and teeth shapes raise the upper lip with little
                // mandibular movement. Measure separation on the same vertex pairs
                // as the source rig, including complex eye-and-mouth morphs.
                bool crying = reaction == Response.Tears;
                bool bright = reaction == Response.Courtesy || reaction == Response.Victory ||
                    mood == FacialMood.Cheerful || reaction == Response.Breathe;
                float restGap = limited ? 2.35f : crying ? 6.25f :
                    reaction == Response.Notice || reaction == Response.Impact ? 5.65f :
                    serious ? 4.7f : bright ? 5.7f : 4.45f;
                float spokenGap = limited ? 4.85f : Mathf.Min(11.65f, 9.6f + 2.05f * voiceStress);
                float gapLimit = Mathf.Lerp(restGap, spokenGap, voice);
                float sum = 0f, corners = 0f;
                int n = final.Length;
                for (int i = 0; i < n; i++)
                {
                    int units = oralRange[n + i];
                    float displacement = final[i] * units * .002f;
                    if (units <= 5) corners += displacement;
                    else sum += displacement;
                }
                float room = Mathf.Max(.01f, gapLimit - corners);
                if (sum > room)
                {
                    float scaleGap = room / sum;
                    for (int i = 0; i < n; i++) if (oralRange[n + i] > 5) final[i] *= scaleGap;
                    sum = room;
                }
                separationMM = sum + corners;
            }

            void ApplySignatureEyes(SkinnedMeshRenderer face)
            {
                float amount = Mathf.Clamp01(tears * Mathf.Min(FacialConfig.Intensity, 1.12f));
                if (signatureEyes == null)
                {
                    if (redLevel <= 0 && amount < .013f) return;
                    signatureEyes = new RaidSignatureEyes();
                }
                signatureEyes.Update(face, redLevel, amount, bank.Model);
            }
        }
    }
}
