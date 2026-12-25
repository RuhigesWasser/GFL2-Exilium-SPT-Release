using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        // Speech and the physical state of the squad are independent inputs. A line
        // can colour an ongoing rescue, never create a casualty or complete a revive.
        private sealed partial class RaidPerformance
        {
            SpokenLine spoken;
            string voiceOwner;
            LinePart spokenPart;
            bool partActive, partApplied, partTwo, speechEyes;
            float partStart, partEnd, partAccent, partLift, partGain;
            float lastSpokenWink = -100, winkAt = -100;
            internal string spokenTag;
            internal float speechTurn, speechAccent;

            void SelectLine(ActorFacialState st, string path, float now, float end)
            {
                EndCadence();
                spoken = null; partActive = partApplied = false;
                voiceOwner = st?.BoundCharId;
                spokenTag = null; speechTurn = speechAccent = 0;
                winkAt = -100;
                if (!FacialConfig.SpokenRaidFaces || !Rendering.RaidWorldReady.IsBattleRaid ||
                    st == null || st.IsPortrait ||
                    (!st.IsLocal && !st.IsFriendly) || string.IsNullOrEmpty(path)) return;
                if (PreviewActor(st.BoundCharId)) SelectCadence(st.BoundCharId, path, end - now);
                else spoken = SpokenLines.Find(st.BoundCharId, path, end - now);
                if (spoken == null) return;
                speechTurn = spoken.Turn;
                if (lineAction == DirectionKey.Open)
                {
                    // Two lines say she is getting serious, without saying she opens
                    // her eyes. Those need the actual protection / combat predicate.
                    if (spoken.EyeDelay >= 60f) meaningfulUntil = -100;
                    else switchedAt = now + spoken.EyeDelay;
                }
            }

            void PrepareLine(ActorFacialState st, float now)
            {
                spokenTag = null; partApplied = partActive = speechEyes = false;
                partGain = partLift = 0f;
                if (spoken == null) return;
                if (!FacialConfig.SpokenRaidFaces || st.BoundCharId != spoken.Actor ||
                    (!st.IsFriendly && !st.IsLocal) || now >= st.VoiceEndAt || now < st.VoiceStartedAt)
                {
                    spoken = null;
                    return;
                }
                float time = now - st.VoiceStartedAt;
                if (time < spoken.Start || time > spoken.Tail) return;
                partTwo = spoken.Turn > 0 && time >= spoken.Turn;
                spokenPart = partTwo ? spoken.Last : spoken.First;
                partStart = st.VoiceStartedAt + (partTwo ? spoken.Turn : spoken.Start);
                partEnd = st.VoiceStartedAt + (partTwo || spoken.Turn == 0 ? spoken.Tail : spoken.Turn);
                speechAccent = partTwo ? spoken.SecondAccent : spoken.FirstAccent;
                partAccent = st.VoiceStartedAt + speechAccent;
                float age = now - partStart, remain = partEnd - now;
                float span = Mathf.Max(.07f, partEnd - partStart);
                float width = Mathf.Clamp(span * .24f, .145f, .62f) * (1f - .13f * spoken.Pace);
                float onset = spokenPart.Urgent || spoken.ShortRemark ? .10f : .21f;
                float fade = Ease((age + .042f) / Mathf.Min(onset, span * .24f)) *
                    Ease((remain + .016f) / Mathf.Min(.34f, span * .22f));
                float lead = Ease((now - partAccent + width) / width);
                partLift = lead * Ease((partAccent + width * 1.47f - now) / (width * 1.47f));
                float settle = Ease((age - 2.05f) / 2.4f);
                float energy = .73f + .25f * partLift + .08f * lineLift - .17f * settle;
                if (spokenPart.Urgent) energy = Mathf.Max(energy, 1f - .39f * Ease(age / .72f));
                partGain = spokenPart.Gain * fade * energy;
                if (spokenPart.Tone == LineTone.None) return;
                partActive = true;
            }

            // Preserve the original line-specific form when tactically appropriate,
            // including the actual speaker on a two-person exchange.
            string SpokenCue()
            {
                if (lineAction == DirectionKey.Host) return "Phaetusa";
                if (lineAction == DirectionKey.Kuro) return "Sweeper";
                if (lineAction == DirectionKey.Rim) return "WetEye";
                if (lineAction == DirectionKey.Drowsy) return "Yawn";
                if (lineAction == DirectionKey.Bright) return "Starryeye";
                if (lineAction == DirectionKey.Food) return "Yummy";
                if (lineAction == DirectionKey.Freeze) return "Freeze";
                return key;
            }

            bool TrySpokenAct(ActorFacialState st, float now, bool danger, ref FacialMood mood)
            {
                if (!partActive) return false;
                if (critical || now < st.PainUntil || now - impact < .64f) return false;
                bool priority = (st.IsFriendly && !st.IsLocal && CommanderEvent.Down) ||
                    assigned || treating || forceGuard || now - allyFell < 3.4f;
                bool busy = danger || underFire || running || now - report < .52f ||
                    now < taskEnd || now - shot < 1.13f || closeScope > .2f;
                var part = spokenPart;
                if (part.Bright && (busy || priority || now - impact < 1.48f ||
                    (mood == FacialMood.FierceProtect && !spoken.Rescue))) return false;
                // Keep physical cue handling for the weapon, binoculars and the patient.
                if (part.Tone == LineTone.Focus && (busy || priority || isBag && !spoken.Selected)) return false;
                if (!spoken.Rescue && !spoken.Alarm && (reaction == Response.Defend || reaction == Response.Aid)) return false;
                if (priority && !spoken.Rescue && !spoken.Alarm && part.Tone != LineTone.Resolve &&
                    part.Tone != LineTone.Sharp && part.Tone != LineTone.Concern && !part.Urgent) return false;
                if (busy && part.Tone == LineTone.Doubt) return false;
                if (now < taskEnd && !part.Urgent && !spoken.Alarm) return false;
                if (st.IsFriendly && !st.IsLocal && CommanderEvent.Down && !witnessed && !helperNow &&
                    spoken.Rescue && !spoken.Alarm) return false;

                bool guard = part.Tone == LineTone.Sharp || part.Tone == LineTone.Resolve;
                bool check = part.Tone == LineTone.Focus;
                bool upper = part.Eyes || (busy && !part.Bright) || spoken.Conflicting;
                var take = part.Take;
                // A missing one-off or a costume with no authored Shy loop only gets
                // a light supported expression; do not borrow another character's clip.
                float gain = partGain;
                if (take == NativeFaceTake.Shy && !bank.Has(take))
                {
                    take = NativeFaceTake.Happy;
                    gain *= .39f;
                }
                if ((take == NativeFaceTake.Startle || take == NativeFaceTake.Surprise) &&
                    !bank.Has(NativeFaceTake.Startle) && !bank.Has(NativeFaceTake.Surprise))
                    upper = true;
                if (take == NativeFaceTake.Relax && !bank.Has(take) && !bank.Has(NativeFaceTake.Relief))
                    return false;
                if (!bank.Has(Supported(take))) return false;
                if (busy) gain *= .72f;
                string label = SpokenCue();
                if (check && !partTwo && !spoken.Selected && !spoken.Rescue && !spoken.Conflicting &&
                    (PersonalTake(persona.Who, key ?? "") != NativeFaceTake.Rest ||
                     PersonalTake(persona.Who, Alias(key) ?? "") != NativeFaceTake.Rest)) return false;
                if (lineAction == DirectionKey.Kuro && guard) take = NativeFaceTake.Resolve;
                cueLabel = label;
                Act(guard ? Response.Defend : part.Bright ? Response.Courtesy :
                    part.Urgent ? Response.Alert : Response.Voice,
                    take, gain, now - partStart, ref mood, upper, partEnd - now);
                if (busy && (underFire || danger)) mood = FacialMood.CombatFocus;
                else if (part.Tone == LineTone.Concern) mood = FacialMood.WarmConcern;
                else if (part.Urgent) mood = FacialMood.AlertTense;
                else if (part.Tone == LineTone.Doubt || check) mood = FacialMood.AlertTense;
                else if (part.Tone == LineTone.Shy) mood = FacialMood.ShyWarm;
                else if (part.Bright) mood = FacialMood.FriendlySmile;
                else if (guard && spoken.ShortRemark) mood = FacialMood.CombatFocus;
                partApplied = true; speechEyes = !busy && !priority;
                spokenTag = part.Name;
                return true;
            }

            void AttendToSpeech(ActorFacialState st, float now, ref FacialMood mood)
            {
                if (!partActive || partApplied || critical || now < st.PainUntil) return;
                // An ongoing rescue supplies its own look target, tear progression and
                // stress posture. Spoken information may refine only compatible beats.
                if (reaction == Response.Tears || reaction == Response.Aid || reaction == Response.Check ||
                    reaction == Response.Notice || reaction == Response.Distress || reaction == Response.Return)
                {
                    if (spoken.Conflicting || spokenPart.Bright) return;
                    if (!spoken.Rescue && !spoken.Alarm) return;
                    spokenTag = spokenPart.Name;
                    portrayalWeight = Sat(portrayalWeight * (.945f + .13f * partLift));
                    if (tearGoal > .01f && closeEnough && spokenPart.Wet > 0)
                        tearGoal = Sat(tearGoal * (1f + .13f * spokenPart.Wet * partLift));
                }
                else if (reaction == Response.Breathe && spoken.Rescue && !CommanderEvent.Down &&
                         now - assistEnded > 1.05f && !attendingOther)
                {
                    TrySpokenAct(st, now, now - report < .64f || now - impact < .96f, ref mood);
                }
            }

            LipEmotionKind LineLip(LipEmotionKind normal)
            {
                if (!partApplied || !partActive || spoken.Conflicting) return normal;
                if (spokenPart.Bright) return LipEmotionKind.Happy;
                if (spokenPart.Tone == LineTone.Concern) return LipEmotionKind.Sad;
                if (spokenPart.Tone == LineTone.Sharp) return LipEmotionKind.Angry;
                if (spokenPart.Urgent || spokenPart.Tone == LineTone.Focus ||
                    spokenPart.Tone == LineTone.Resolve) return LipEmotionKind.Tense;
                return LipEmotionKind.Neutral;
            }

            void BrowFromStory(float signed, FacialSlot high, FacialSlot low, float amount)
            {
                if (Mathf.Abs(signed) < .025f) return;
                int add = schema.Resolve(signed > 0 ? high : low);
                int sub = schema.Resolve(signed > 0 ? low : high);
                float w = Mathf.Abs(signed) * amount;
                if (add >= 0) target[add] = Mathf.Min(100f, target[add] + (100 - target[add]) * .37f * w);
                if (sub >= 0 && sub != add) target[sub] *= 1 - .45f * w;
            }

            // The signs come from her own verified acting preset. They bias existing
            // channels, they are not absolute Live2D weights or a synthetic mouth pose.
            void LineGesture(float now)
            {
                if (!partApplied || !partActive || spoken.Conflicting || !speechEyes || protectedEyes ||
                    CommanderEvent.Down || running || underFire || critical || closeScope > .03f ||
                    heldBreath > .25f || now < taskEnd || now - impact < .95f || now - report < .75f) return;
                var p = spokenPart;
                float strength = Mathf.Min(1f, partGain * (.75f + .43f * partLift + .16f * lineLift));
                if (p.BrowL != 0 || p.BrowR != 0)
                {
                    int leftUp = schema.Resolve(FacialSlot.BrowUpL);
                    int rightUp = schema.Resolve(FacialSlot.BrowUpR);
                    if (leftUp >= 0 && leftUp == rightUp)
                        BrowFromStory((p.BrowL + p.BrowR) * .5f, FacialSlot.BrowUpL, FacialSlot.BrowInDownL, strength);
                    else
                    {
                        BrowFromStory(p.BrowL, FacialSlot.BrowUpL, FacialSlot.BrowInDownL, strength);
                        BrowFromStory(p.BrowR, FacialSlot.BrowUpR, FacialSlot.BrowInDownR, strength);
                    }
                }
                if (p.Gesture)
                {
                    // A wink may occur once in the corresponding phrase, not once
                    // per syllable or again when a renderer comes back on screen.
                    float gap = now - partAccent;
                    if (gap > -.86f && gap < .03f && now - lastSpokenWink > 6.8f)
                    {
                        doubleAt = -90;
                        nextBlink = Mathf.Max(nextBlink, partAccent + .65f);
                    }
                    if (gap >= -.13f && gap <= .075f && now - lastSpokenWink > 6.8f &&
                        now - lastBlink > .47f && blinkValue < .06f && sustained < .05f &&
                        now - allyFell > 3.6f && now - commanderHit > 2.85f)
                    {
                        lastSpokenWink = now; winkAt = now;
                        doubleAt = -90; nextBlink = Mathf.Max(nextBlink, now + 1.20f);
                    }
                    float w = Window(now - winkAt, .122f, .114f, .206f);
                    if (w > 0)
                    {
                        if (p.Left < .5f) ProtectOpenSide(FacialSlot.EyeCloseDownL, FacialSlot.EyeCloseUpL, w);
                        if (p.Right < .5f) ProtectOpenSide(FacialSlot.EyeCloseDownR, FacialSlot.EyeCloseUpR, w);
                        storyLeft = Mathf.Max(storyLeft, w * p.Left);
                        storyRight = Mathf.Max(storyRight, w * p.Right);
                        storyName = p.Name;
                    }
                }
                else
                {
                    storyLeft = Mathf.Max(storyLeft, p.Left * strength);
                    storyRight = Mathf.Max(storyRight, p.Right * strength);
                }
            }

            void ProtectOpenSide(FacialSlot low, FacialSlot high, float amount)
            {
                int a = schema.Resolve(low), b = schema.Resolve(high);
                if (a >= 0) target[a] *= 1 - amount * .86f;
                if (b >= 0 && b != a) target[b] *= 1 - amount * .86f;
            }

            bool LineGlance(float now)
            {
                if (!partApplied || !partActive || !speechEyes || protectedEyes || CommanderEvent.Down ||
                    now < partStart || now >= partEnd || underFire || running || now - report < .88f ||
                    now - impact < 1.36f || now - shot < 1.6f || now < taskEnd || spoken.Conflicting) return false;
                float x = spokenPart.X, y = spokenPart.Y;
                if (Mathf.Abs(x) + Mathf.Abs(y) < .025f) return false;
                float w = partLift * Ease((now - partStart) / .16f) * Ease((partEnd - now) / .22f);
                if (w < .12f) return false;
                // Screen X of the front-view reference is opposite the head's local X.
                Track(now, LookReason.Cue, Mathf.Clamp(-x * 11.8f, -5.7f, 5.7f) * w,
                    Mathf.Clamp(y * 9.1f, -4.7f, 3.8f) * w, .62f);
                return true;
            }
        }
    }
}
