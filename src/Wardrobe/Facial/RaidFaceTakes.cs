using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            NativeFaceTake SelectTake(FacialMood mood, float now, out float scale)
            {
                scale = 0;
                bool active = now < phraseEnd + .55f && phrase > -1;
                if (male)
                {
                    // No female expressions, no authored substitute emotion. His own original
                    // interaction, high score, exertion, miss and recovery clips are available.
                    switch (mood)
                    {
                        case FacialMood.Cheerful: scale = .75f; return NativeFaceTake.Success;
                        case FacialMood.FriendlySmile:
                        case FacialMood.AffectionWarm: scale = .49f; return NativeFaceTake.Success;
                        case FacialMood.WarmConcern:
                        case FacialMood.AnxiousWorried:
                        case FacialMood.ShockedHurt: scale = .48f; return NativeFaceTake.Setback;
                        case FacialMood.WeakExhausted: scale = .55f; return NativeFaceTake.Recover;
                        case FacialMood.PainBurst: scale = .60f; return NativeFaceTake.Brace;
                        case FacialMood.CombatFocus:
                        case FacialMood.AngryFierce:
                        case FacialMood.FierceProtect: scale = .50f; return NativeFaceTake.Brace;
                    }
                    if (running) { scale = .52f; return NativeFaceTake.Exert; }
                    if (now - afterRun < 2.4f && exert > .24f) { scale = .39f; return NativeFaceTake.Recover; }
                    if (active || listen > .22f) { scale = .36f; return NativeFaceTake.Observe; }
                    return NativeFaceTake.Rest;
                }
                switch (mood)
                {
                    case FacialMood.FriendlySmile:
                        scale = active && intent == RaidIntent.Answer && (key == "Roger" || key == "Ready") ? .45f : .75f;
                        return NativeFaceTake.Happy;
                    case FacialMood.Cheerful:
                        scale = .97f;
                        return NativeFaceTake.Happy;
                    case FacialMood.AffectionWarm:
                    case FacialMood.ShyWarm:
                        scale = .90f;
                        if ((mood == FacialMood.ShyWarm || active &&
                            (key == "ThankYou" || key == "Cmd_ThankYou" || key == "Praise_DollRescueSave" ||
                             key == "Bag_Close")) && bank.Has(NativeFaceTake.Shy))
                            return NativeFaceTake.Shy;
                        return NativeFaceTake.Happy;
                    case FacialMood.WarmConcern:
                        scale = .52f;
                        if (active && intent == RaidIntent.Disagree && bank.Has(NativeFaceTake.Confused)) return NativeFaceTake.Confused;
                        return NativeFaceTake.Sad;
                    case FacialMood.AnxiousWorried:
                        scale = .73f; return NativeFaceTake.Sad;
                    case FacialMood.FierceProtect:
                        scale = .84f; return NativeFaceTake.Angry;
                    case FacialMood.AngryFierce:
                        scale = .91f; return NativeFaceTake.Angry;
                    case FacialMood.WeakExhausted:
                        scale = .63f; return NativeFaceTake.Sad;
                    case FacialMood.PainBurst:
                        scale = .64f; return NativeFaceTake.Sad;
                    case FacialMood.ShockedHurt:
                        if (bank.Has(NativeFaceTake.Surprise)) { scale = .73f; return NativeFaceTake.Surprise; }
                        if (bank.Has(NativeFaceTake.Confused)) { scale = .61f; return NativeFaceTake.Confused; }
                        // Use a defensive blink and refocus, without inventing a surprise face.
                        scale = .28f; return NativeFaceTake.Sad;
                    case FacialMood.CombatFocus:
                        scale = .22f + .16f * heat + .10f * aim;
                        return NativeFaceTake.Angry;
                    case FacialMood.AlertTense:
                        if (bank.Has(NativeFaceTake.Observe)) { scale = .62f; return NativeFaceTake.Observe; }
                        if (active && intent == RaidIntent.Check && bank.Has(NativeFaceTake.Confused))
                        { scale = .43f; return NativeFaceTake.Confused; }
                        if (now - scan >= 5.5f && (!active || intent != RaidIntent.Inspect))
                        { scale = (.105f + .13f * tension); return NativeFaceTake.Angry; }
                        break;
                }
                if (resting > .37f && bank.Has(NativeFaceTake.Relax)) { scale = .54f; return NativeFaceTake.Relax; }
                return NativeFaceTake.Rest;
            }

            void SampleTakes(ActorFacialState st, FacialMood mood, float now, float dt)
            {
                int n = target.Length;
                Array.Clear(native, 0, n);
                Array.Clear(target, 0, n);
                var kind = SelectTake(mood, now, out float amount);
                var loop = bank.Take(kind);
                // Zero source channels means no pose on that region. The actor may still
                // blink, breathe, look, use their own speech channels and react physically.
                if (loop == null) { kind = NativeFaceTake.Rest; amount = 0; }
                bool restingOnly = kind == NativeFaceTake.Rest;
                bool urgent = FastState(mood) || mood == FacialMood.PainBurst;
                bool positive = kind == NativeFaceTake.Happy || kind == NativeFaceTake.Shy || kind == NativeFaceTake.Success;
                if (lastSignal != signals || lastMood != mood || activeTake != kind)
                {
                    bool again = kind == activeTake && lastMood == mood;
                    bool restart = !again || now - nativeStart > 1.3f && !urgent;
                    lastSignal = signals;
                    if (restart)
                    {
                        activeTake = kind;
                        // An actor can come into view during an existing reply. Resume
                        // the native motion from that point instead of repeating its start.
                        nativeStart = now;
                        if (now - began < .04f && phrase < now && now < phraseEnd && st.EventMood == mood &&
                            st.EventUntil > now && !urgent && !critical) nativeStart = phrase;
                        var enter = bank.Take(kind, 0);
                        var leave = bank.Take(kind, 2);
                        float length = Mathf.Clamp(Mathf.Max(st.EventUntil, phraseEnd) - nativeStart, 1.18f, 18.5f);
                        if (mood == FacialMood.PainBurst && st.PainUntil > now) length = st.PainUntil - now;
                        if (critical || isBag) length = 45;
                        nativeUntil = nativeStart + length;
                        float onset = positive ? .73f : urgent ? .29f : .59f;
                        nativeEnter = enter == null ? 0 :
                            Mathf.Min(length * .48f, Mathf.Clamp(enter.Seconds * onset, .34f, positive ? 1.47f : 1.05f));
                        nativeTail = leave == null || urgent ? 0 :
                            Mathf.Min(length * .34f, Mathf.Clamp(leave.Seconds * .55f, .38f, 1.25f));
                    }
                    else if (st.EventUntil > now && !urgent)
                        nativeUntil = Mathf.Max(nativeUntil, st.EventUntil);
                }
                float age = now - nativeStart;
                if (isBag && positive) nativeUntil = now + 4f;
                else if (positive && !isBag && nativeUntil > now + 20f)
                    nativeUntil = Mathf.Max(now + .85f, st.EventUntil);
                float phase = Mathf.Repeat((now - restAt) * storyRate, bank.Take(NativeFaceTake.Rest)?.Seconds ?? 2f);
                var idle = bank.Take(NativeFaceTake.Rest);
                float quietGain = male ? .36f : .68f;
                quietGain *= (1f - alert * .72f) * (.91f + inhale * .09f);
                if (atRest > .74f && now >= nextStory && bank.Has(NativeFaceTake.LongRest))
                {
                    storyStart = now; story = NativeFaceTake.LongRest;
                    storyDuration = bank.Take(story).Seconds;
                    nextStory = now + storyDuration + Roll(10f, 24f);
                }
                if (urgent || isBag || now < phraseEnd || gear > .08f || now < heardEnd || running)
                    storyDuration = 0;
                float longAge = now - storyStart;
                float personal = storyDuration > 0 && longAge < storyDuration ?
                    Ease(longAge / .56f) * Ease((storyDuration - longAge) / .56f) * atRest * .74f : 0f;
                if (idle != null) idle.Add(phase / idle.Seconds, quietGain * (1 - personal), target);
                if (personal > .001f) bank.Take(story).Add(longAge / storyDuration, personal, target);

                float volume = .84f + .13f * voiceStress + .08f * lineLift;
                if (positive)
                {
                    float response = Window(age, .20f, .50f, 1.10f);
                    float retain = isBag ? .33f : .63f;
                    volume = Mathf.Lerp(retain, 1f, response);
                    volume += .22f * voiceStress + .14f * lineLift + .10f * listen;
                    if (age > 1.2f && isBag && now - phraseEnd > .15f)
                        volume *= .77f + .23f * inhale;
                }
                if (urgent || mood == FacialMood.WeakExhausted) volume = .86f + .13f * inhale + .05f * voiceStress;
                nativeWeight = !restingOnly ? Sat(amount * volume * Mathf.Lerp(.72f, 1.10f, Sat(stateWeight))) : 0;
                // The region player already reads the original take. Do not add an
                // accelerated duplicate of the same expression beneath the moving face.
                if (living != null && living.active) nativeWeight *= .14f;
                else if (living != null && living.releaseLine && positive) nativeWeight = 0;
                nativeIndex = -1; nativePhase = 0;
                if (!restingOnly && nativeWeight > .001f)
                {
                    int section = 1;
                    float u;
                    if (nativeEnter > 0 && age < nativeEnter)
                    {
                        section = 0;
                        u = age / nativeEnter;
                    }
                    else if (nativeTail > 0 && now > nativeUntil - nativeTail)
                    {
                        section = 2;
                        u = Sat(1 - (nativeUntil - now) / nativeTail);
                    }
                    else
                    {
                        float seconds = Mathf.Max(.05f, loop.Seconds);
                        float speed = male && positive ? 1.36f : 1;
                        u = Mathf.Repeat(Mathf.Max(0, age - nativeEnter) * speed, seconds) / seconds;
                    }
                    nativeIndex = (int)kind * 3 + section;
                    nativePhase = u;
                    bank.Clips[nativeIndex].Add(u, 1, native);
                }
                else if (idle != null || personal > .01f)
                {
                    nativeIndex = personal > .01f ? (int)story * 3 + 1 : 1;
                    nativePhase = personal > .01f ? longAge / storyDuration : (idle != null ? phase / idle.Seconds : 0);
                }
                // Response only after a nearby commander actually looks at this doll.
                // A quiet, short excerpt of that model's own greeting, never a global smile.
                if (restingOnly && mood == FacialMood.Neutral && !male && !protectedEyes &&
                    FacialConfig.EyeGazeEnabled && look == LookReason.Contact && now < contactUntil && bank.Has(NativeFaceTake.Happy))
                {
                    float t = now - acknowledge;
                    var start = bank.Take(NativeFaceTake.Happy, 0);
                    float k = Window(t - .12f, .32f, .21f, .52f);
                    if (k > 0)
                    {
                        nativeIndex = (int)NativeFaceTake.Happy * 3 + (start != null ? 0 : 1);
                        nativePhase = Sat((t - .12f) / 1.05f);
                        nativeWeight = k * .46f;
                        bank.Clips[nativeIndex].Add(nativePhase, 1, native);
                    }
                }

                for (int i = 0; i < n; i++)
                {
                    bool lid = schema.IsEyelidChannel[i];
                    bool isMouth = schema.IsMouthChannel[i];
                    float w = nativeWeight;
                    float a = target[i];
                    if (isMouth)
                    {
                        // Avoid the performance of silent dialogue from the long-idle loop.
                        a *= .58f;
                        if (schema.IsSmileChannel[i]) a *= 1f - focus;
                        if (!mouth.IsCorner(i)) w *= 1 - .64f * talk;
                    }
                    float authored = Mathf.LerpUnclamped(a, native[i], w);
                    if (lid)
                    {
                        // Native poses can include two closed eyes. Keep sight picture available.
                        if (protectedEyes) authored = neutral[i];
                        else if (urgent || aimed || gear > .3f)
                            authored = Mathf.Min(authored, mood == FacialMood.PainBurst ? 51f : 17f);
                        else if (isBag && age > 1.6f) authored = Mathf.Min(authored, 29f);
                        else if (positive && age > .93f)
                        {
                            // Some original smile loops hold a full crescent throughout.
                            // Let the eyes reopen for the next phrase without changing the
                            // source shape or erasing the initial smiling blink.
                            float limit = 36f + 16f * lineLift + 6f * inhale;
                            authored = Mathf.Lerp(authored, Mathf.Min(authored, limit), Ease((age - .93f) / .56f));
                        }
                    }
                    // The rare nonzero constant in a battle rig is retained at rest.
                    target[i] = Mathf.Max(neutral[i] * (1 - w), authored);
                }
                bool distress = critical || mood == FacialMood.PainBurst || mood == FacialMood.AnxiousWorried;
                if (!positive && !protectedEyes)
                {
                    float pressing = distress ? .95f : Mathf.Max(focus * .74f, Mathf.Max(alert * .56f, exert * .49f));
                    if (mood == FacialMood.ShockedHurt) pressing = Mathf.Max(.59f, pressing);
                    mouth.RestoreNativeCorner(target, bank, now - restAt, pressing, distress);
                }
            }
        }
    }
}
