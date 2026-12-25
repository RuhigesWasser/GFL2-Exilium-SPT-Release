using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private enum SmallAction : byte
        {
            None, Confirm, Resettle, LongBlink, Swallow, Exhale, Refocus, CatchBreath,
            Recover, CheckSide, ReleaseJaw, Listening, Fatigue, Brace, DoubleBlink
        }
        private sealed partial class RaidPerformance
        {
            float blinkAt = -90, lastBlink = -90, nextBlink, doubleAt = -90;
            float blinkIn, blinkStay, blinkOut, blinkAmp, shotClosure, sustained, closeScope;
            float gestureAt = -90, nextGesture, gestureLength, gestureScale, gestureSide, lipSeal;
            float lastReportBlink = -90;
            int previousGesture;
            internal SmallAction gesture;
            internal float browPulse, lidPulse, landing, natClosure;

            float Read(float[] data, FacialSlot s)
            {
                int i = schema.Resolve(s);
                return i >= 0 ? data[i] : 0f;
            }
            void Lift(FacialSlot s, float amount)
            {
                int i = schema.Resolve(s);
                if (i < 0 || amount <= 0) return;
                target[i] += amount * (1 - .01f * Mathf.Min(100f, target[i]));
            }
            void Both(FacialSlot l, FacialSlot r, float a, float b)
            {
                if (schema.Resolve(l) == schema.Resolve(r)) Lift(l, Mathf.Max(a, b));
                else { Lift(l, a); Lift(r, b); }
            }

            void BeginBlink(float now, float extent, float pace)
            {
                lastBlink = blinkAt = now;
                blinkAmp = extent; blinkIn = Roll(.061f, .092f) * pace;
                blinkStay = Roll(.012f, .040f) * pace;
                blinkOut = Roll(.13f, .202f) * pace;
                // Native per-model interval is a scale, not a rigid repeating timer.
                float cycle = !bank.Blink && living != null && living.BlinkCapable ? 1f : Mathf.Clamp(bank.Period / 5.6f, .78f, 1.25f);
                nextBlink = now + Roll(2.31f, 5.45f) * cycle * (1f - .20f * tension) *
                    (aimed ? 1.46f : 1f);
            }
            void Blink(float now, float closure)
            {
                blinkValue = 0;
                if (protectedEyes || (!bank.Blink && (living == null || !living.BlinkCapable))) return;
                bool free = now - shot > .48f && now - impact > .66f && now - equipAt > .45f &&
                    heldBreath < .1f && now - fixAt > .16f && !scope;
                if (closure > 46f && now - lastBlink > .68f)
                {
                    // The authored clip already blinks. Do not stack a second eyelid excursion.
                    nextBlink = Mathf.Max(nextBlink, now + 1.21f);
                    doubleAt = -90;
                }
                if (now - report < .11f && reportPower > .44f && !aimed &&
                    now - shot > .67f && now - lastReportBlink > 2.1f && now - lastBlink > .57f)
                {
                    BeginBlink(now, .28f + .52f * reportPower, .78f);
                    lastReportBlink = now; doubleAt = -90;
                }
                if (doubleAt > 0 && now >= doubleAt)
                {
                    if (free && now < doubleAt + .13f && closure < 40)
                        BeginBlink(now, Roll(.50f, .86f), .84f);
                    doubleAt = -90;
                }
                if (now >= nextBlink)
                {
                    if (!free || closure > 38f || now - lastBlink < .60f)
                        nextBlink = now + Roll(.22f, .44f);
                    else
                    {
                        bool soft = aimed || Roll(0, 1) < .17f;
                        float pace = (critical ? 1.40f : .97f) + exert * .15f;
                        if (gesture == SmallAction.LongBlink && now - gestureAt < .7f) pace *= 1.32f;
                        BeginBlink(now, soft ? Roll(.46f, .72f) : 1f, pace);
                        if (!aimed && !soft && Roll(0, 1) < .088f + tension * .067f)
                            doubleAt = now + blinkIn + blinkStay + blinkOut + Roll(.088f, .164f);
                    }
                }
                if (blinkAt > 0) blinkValue = blinkAmp * Window(now - blinkAt, blinkIn, blinkStay, blinkOut);
                if (now - shot < .11f || heldBreath > .4f) blinkValue *= .12f;
            }

            // A small motor action can fill a pause. There are no fabricated emotional
            // presets in this list. Events cut the idle action off and keep their own clock.
            void ChooseGesture(float now, bool talking)
            {
                bool safe = speed < 1.65f && alert < .59f && !critical && gear < .06f && !talking;
                if (aimed || now - shot < 1.1f || now - impact < .95f || gear > .26f || running)
                {
                    gesture = SmallAction.None;
                    nextGesture = Mathf.Max(nextGesture, now + .80f);
                    return;
                }
                if (now < nextGesture) return;
                float u = Roll(0, 1);
                SmallAction which;
                if (listen > .15f) which = SmallAction.Listening;
                else if (critical || spent || strain > .32f) which = u < .52f ? SmallAction.CatchBreath : SmallAction.Fatigue;
                else if (resting > .4f) which = SmallAction.Recover;
                else if (!safe)
                    which = u < .38f ? SmallAction.Refocus : u < .7f ? SmallAction.CheckSide : SmallAction.Brace;
                else if (u < .11f) which = SmallAction.LongBlink;
                else if (u < .19f) which = SmallAction.DoubleBlink;
                else if (u < .32f) which = SmallAction.ReleaseJaw;
                else if (u < .46f) which = SmallAction.Swallow;
                else if (u < .58f) which = SmallAction.Resettle;
                else if (u < .73f) which = SmallAction.Exhale;
                else if (u < .89f) which = SmallAction.Confirm;
                else which = SmallAction.Refocus;
                if ((int)which == previousGesture)
                    which = which == SmallAction.Refocus ? SmallAction.Resettle : SmallAction.Refocus;
                previousGesture = (int)which;
                gesture = which;
                gestureAt = now; gestureLength = Roll(.70f, 1.37f);
                gestureScale = Roll(.72f, 1f); gestureSide = Sign();
                nextGesture = now + (safe ? Roll(3.3f, 7.42f) : Roll(2.45f, 5.28f));
                if ((which == SmallAction.LongBlink || which == SmallAction.DoubleBlink) &&
                    now - lastBlink > 1.4f && (bank.Blink || living != null && living.BlinkCapable))
                {
                    BeginBlink(now, .99f, which == SmallAction.LongBlink ? 1.43f : .87f);
                    if (which == SmallAction.DoubleBlink) doubleAt = now + .39f;
                }
            }

            void BodyAccents(ActorFacialState st, FacialMood mood, float now, float dt)
            {
                ChooseGesture(now, now < phraseEnd);
                float t = (now - gestureAt) / Mathf.Max(.05f, gestureLength);
                float g = Window(t, .23f, .18f, .59f) * gestureScale;
                if (t > 1) gesture = SmallAction.None;
                float see = FacialConfig.EyeGazeEnabled && !protectedEyes ? 1 : 0;
                float sa = see * Mathf.Min(1, Mathf.Abs(st.SmoothedEyeYawDeg) * .145f);
                float when = now - arrived;
                float examine = attention * (1 - .83f * aim) * (1 - .56f * gear) * see;
                browPulse = Window(when, .111f, .42f * dwell, .39f) * examine;
                lidPulse = Window(when - .076f, .156f, dwell, .55f) * examine;
                landing = Window(when - .20f, .23f, .11f, .63f) * examine;
                float turn = Mathf.Abs(headTurn) * see;
                float flinch = Window(now - impact, .037f, .077f, .265f) * wound;
                float startle = Window(now - report, .052f, .085f, .43f) * reportPower;
                float jam = Window(now - malfunction, .060f, .12f, .34f);
                float crouchOn = Window(now - posGuard, .19f, .25f, .53f);
                float ready = Window(now - equipAt, .12f, .13f, .32f);
                float call = Window(now - phrase, .115f, .15f, .40f);
                float tail = Window(now - phraseEnd, .13f, .12f, .60f);
                float absorb = Window(now - heard, .17f, .22f, .53f);
                float taskPeak = Window(now - task, .18f, .48f, .53f) * gear;
                bool strong = FastState(mood) || aimed || mood == FacialMood.PainBurst;
                bool gentle = mood == FacialMood.Cheerful || mood == FacialMood.AffectionWarm ||
                    mood == FacialMood.FriendlySmile || mood == FacialMood.ShyWarm;
                bool command = intent == RaidIntent.Command || intent == RaidIntent.Engage ||
                    intent == RaidIntent.Warn || intent == RaidIntent.Listen;
                float firm = strong ? .90f : gentle ? .14f : .56f;
                float release = Window(now - afterRun, .24f, .12f, .93f);
                float soft = Window(now - recovery, .56f, .40f, 1.2f);
                float strainRise = Mathf.Max(flinch, .54f * heat);
                float exhale = 1 - inhale;
                float tip = gesture == SmallAction.Confirm || gesture == SmallAction.Listening ? g : 0;
                float narrow = gesture == SmallAction.Refocus || gesture == SmallAction.Brace ? g : 0;
                float arch = gesture == SmallAction.CheckSide || gesture == SmallAction.Resettle ? g : 0;
                float tired = gesture == SmallAction.Fatigue || gesture == SmallAction.CatchBreath ? g : 0;
                float rest = gesture == SmallAction.Exhale || gesture == SmallAction.Recover ||
                    gesture == SmallAction.ReleaseJaw ? g : 0;
                float swallow = gesture == SmallAction.Swallow ? g : 0;
                float answer = now < phraseEnd && !command && !strong ? 1 : 0;
                float lift = (1 - focus * .77f) * (3.2f * inhale + 7f * tip + 6f * tail + 7f * soft +
                    12f * startle + 8f * absorb + 13.6f * lineLift * answer + 7f * listen + 16f * jam);
                float asymmetric = (1 - .81f * aim) * (browSide * (11f * browPulse + 3.3f * sa)
                    + gestureSide * arch * 12f + accentSide * answer * (lineLift * 7f + call * 9f) + side * (gear * 5.2f + jam * 14f));
                float concentration = 3.1f * inhale + focus * (male ? 21f : 32f) + 18f * heat + 7f * turn + 9f * narrow +
                    12f * strainRise + 12f * taskPeak + 11f * ready + 5f * crouchOn + 7f * poseLevel +
                    (10f * browPulse + 6f * lidPulse + 6f * sa * alert + 16f * voiceStress + 6f * lineLift) * firm;
                if (command) concentration += 13f * call + 9f * lineLift;
                concentration *= 1 - .39f * release;
                float skew = (5.7f * browSide * lidPulse + shift * heat * 7f + side * flinch * 10f + gear * side * 7f);
                Both(FacialSlot.BrowUpL, FacialSlot.BrowUpR, lift + Mathf.Max(0, -asymmetric), lift + Mathf.Max(0, asymmetric));
                Both(FacialSlot.BrowInDownL, FacialSlot.BrowInDownR, concentration - skew, concentration + skew);
                float down = 4f * alert + 8f * gear + 7f * heldBreath + 12f * flinch + 7f * tired;
                Both(FacialSlot.BrowDownL, FacialSlot.BrowDownR, down + .28f * asymmetric, down - .28f * asymmetric);

                // Separate muscle effort from the native emotional take. Eye opening and
                // lower-lid lift have limited physical room, especially on rigs with glasses.
                float squint = (strong ? 5f : 0) + 17f * focus + 7f * gear + 10f * sa * alert +
                    13f * lidPulse + 5f * narrow + 7f * exert + 9f * heldBreath + 12f * flinch + 4f * heat;
                float upper = 2.3f * exhale + 6f * gear + 7f * alert + 6.5f * lidPulse + 8f * taskPeak +
                    4.2f * landing + 6f * sa * alert + 9.3f * narrow + 9f * strain + 8f * tired + 5f * release +
                    7f * crouchOn + 6.2f * rest + 7.1f * settling + 3.2f * swallow +
                    (headLow ? 4.7f : 0) + (see > 0 ? Mathf.Max(0, -st.SmoothedEyePitchDeg) * 1.44f : 0);
                float lower = 4f * exert + 5.7f * landing + 4.8f * alert + 7.5f * heat + 7.1f * strainRise;
                if (schema.Resolve(FacialSlot.EyeSquintL) < 0)
                { upper += squint * .23f; lower += squint * .31f; }
                if (protectedEyes) upper = lower = squint = 0;
                if (!protectedEyes)
                {
                    Both(FacialSlot.EyeGlareL, FacialSlot.EyeGlareR, squint * .81f, squint * .81f);
                    Both(FacialSlot.EyeSquintL, FacialSlot.EyeSquintR, squint * .77f, squint * .77f);
                    float liftEye = Mathf.Min(16f, (2.8f * inhale + lineLift * 6.6f + tip * 6f + 7f * absorb + 5f * tail)) * (1 - aim);
                    Both(FacialSlot.EyeSmallL, FacialSlot.EyeSmallR, liftEye, liftEye);
                    float offset = side * (4.3f * taskPeak + 3.5f * g * tired) + browSide * 3.9f * lidPulse;
                    float duck = Window(now - impact, .027f, .058f + concussion * .093f, .27f);
                    float pain = mood == FacialMood.PainBurst ? 14f + 12f * inhale : 0;
                    float fatigue = critical ? 22f + exhale * 11f : 0;
                    float jaw = fatigue + pain + 11f * exert + 12f * gear * aim;
                    upper = Mathf.Min(upper + jaw, critical ? 70f : strong ? 42f : 38f);
                    Both(FacialSlot.EyeCloseDownL, FacialSlot.EyeCloseDownR, upper - offset, upper + offset);
                    Both(FacialSlot.EyeCloseUpL, FacialSlot.EyeCloseUpR, lower - skew * .22f, lower + skew * .22f);
                    shotClosure = recoil * Window(now - shot, .026f, .016f, .118f) * (scope ? .13f : .34f);
                    sustained = Mathf.Max(duck * (.67f + .29f * wound), shotClosure);
                }
                closeScope = Follow(closeScope, aimed && scope && !protectedEyes ? 1 : 0, dt, .086f, .16f);
                // Breath and speech use only existing aperture/teeth shapes on this actor.
                lipSeal = Sat(.84f * swallow + .54f * landing + .6f * gear + .62f * heldBreath);
                float jawDrive = (.048f + .25f * load + .046f * injury + .11f * exert) * inhale + .14f * release +
                    .09f * rest + .13f * tired + .079f * soft + .039f * tail + .028f * absorb;
                if (critical) jawDrive += .09f + .08f * inhale;
                if (!aimed) jawDrive += exert * .07f;
                if (mood == FacialMood.PainBurst) jawDrive += .25f * flinch + .14f * Window(now - lastState, .08f, .13f, .47f);
                float clenched = .19f * heat + .07f * focus + .062f * gear + .12f * strainRise;
                mouth.Rest(target, jawDrive * (1 - lipSeal) * (1 - .66f * aim) * (1 - talk), clenched * (1 - talk));
            }
        }
    }
}
