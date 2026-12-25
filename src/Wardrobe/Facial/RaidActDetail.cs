using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            float lastWink = -100, lastYawn = -100;
            internal float storyLeft, storyRight;
            internal string storyName;

            // A voice take belongs to its actual speaker. A shared interaction key
            // alone does not identify which person or which side of the exchange.
            bool PlaySpokenDirection(string role, float now, bool danger, ref FacialMood mood)
            {
                if (now < directionAt || now >= directionEnd || spokenRole != role || lineAction == DirectionKey.None)
                    return false;
                float age = now - directionAt, left = directionEnd - now;
                NativeFaceTake requested = lineTake;
                bool dark = lineAction == DirectionKey.Kuro;
                if (lineAction == DirectionKey.Closed || lineAction == DirectionKey.Half || lineAction == DirectionKey.Open)
                    return false;
                if (requested == NativeFaceTake.Rest && !dark) return false;
                bool pleasant = requested == NativeFaceTake.Happy || requested == NativeFaceTake.Shy ||
                    requested == NativeFaceTake.Relax;
                if (pleasant && (underFire || danger || running || forceGuard || now - allyFell < 2.65f ||
                    mood == FacialMood.AnxiousWorried)) return false;
                if (dark && requested == NativeFaceTake.Rest)
                    requested = intent == RaidIntent.Engage || intent == RaidIntent.Warn || forceGuard
                        ? NativeFaceTake.Resolve : NativeFaceTake.Observe;
                if (underFire && requested != NativeFaceTake.Resolve && requested != NativeFaceTake.Angry &&
                    requested != NativeFaceTake.Observe) return false;
                cueLabel = dark ? "Sweeper" : lineAction == DirectionKey.Host ? "Phaetusa" :
                    lineAction == DirectionKey.Rim ? "WetEye" : lineAction == DirectionKey.Drowsy ? "Yawn" :
                    lineAction == DirectionKey.Bright ? "Starryeye" : lineAction == DirectionKey.Food ? "Yummy" :
                    lineAction == DirectionKey.Freeze ? "Freeze" : key;
                bool severe = requested == NativeFaceTake.Angry || requested == NativeFaceTake.Resolve;
                if (severe && dark) requested = NativeFaceTake.Resolve;
                float amount = severe ? .93f : pleasant ? .82f : .80f;
                if (dark && requested == NativeFaceTake.Shy) amount = .52f;
                amount *= (.84f + .16f * Window(age, .21f, .61f, 1.28f)) * Ease(left / .39f);
                Act(severe ? Response.Defend : pleasant ? Response.Courtesy : Response.Voice,
                    requested, amount, age, ref mood, underFire, left);
                return true;
            }

            // Story references are checked per speaking form. Only use the motions
            // reproducible with this particular three-dimensional face. Timeline,
            // the conditions and the transitions are local staging choices.
            void StoryGesture(ActorFacialState st, float now)
            {
                storyLeft = storyRight = 0; storyName = null;
                bool guard = underFire || critical || running || now < st.PainUntil || now < taskEnd ||
                    now - report < .73f || now - impact < .86f;
                if (guard)
                {
                    lastWink = lastYawn = -100;
                    return;
                }
                string role = persona.Who;
                if (role == "springfield")
                {
                    // EMO_Springfield_Wink_01, M23003/458. Only the left eye closes.
                    bool thanks = spoken == null && (key == "Cmd_ThankYou" || key == "Cmd_GoodWork" || key == "ThankYou") &&
                        now > phrase + .21f && now < phrase + .46f;
                    bool reply = spoken == null && reaction == Response.Breathe && highTrust && now - assistEnded > 1.32f &&
                        now - assistEnded < 1.50f && (helpedAt >= followedAt || st.BodyId == CommanderEvent.Helper);
                    if ((thanks && !CommanderEvent.Down || reply) && now - lastWink > 9.5f && now - lastBlink > .54f &&
                        now - allyFell > 4 && now - commanderHit > 2.9f)
                    {
                        lastWink = now; doubleAt = -90; nextBlink = Mathf.Max(nextBlink, now + 1.15f);
                    }
                    if (now - lastWink < .53f)
                    {
                        storyName = "Wink";
                        storyLeft = Window(now - lastWink, .12f, .155f, .215f);
                        int rightD = schema.Resolve(FacialSlot.EyeCloseDownR);
                        int rightU = schema.Resolve(FacialSlot.EyeCloseUpR);
                        if (rightD >= 0) target[rightD] *= 1f - .87f * storyLeft;
                        if (rightU >= 0) target[rightU] *= 1f - .87f * storyLeft;
                    }
                }
                if (role == "mishty" && !CommanderEvent.Down)
                {
                    // EMO_Mechty_Yawn_01 (A10004/152). A single sleepy close,
                    // with the voice driving the mouth. Sleep cannot override ADS.
                    if (SpeakingAs(DirectionKey.Drowsy, now) && directionAt > lastYawn &&
                        now > directionAt + .14f && now < directionAt + .55f && now - lastYawn > 5)
                    {
                        lastYawn = now; doubleAt = -90; nextBlink = Mathf.Max(nextBlink, now + 1.46f);
                    }
                    if (now - lastYawn < 1.19f)
                    {
                        storyName = "Yawn"; storyLeft = storyRight = Window(now - lastYawn, .31f, .24f, .59f);
                    }
                }
                if (reaction == Response.Tears && role == "colphne" && !treating)
                {
                    // M26003: Tear, then Cry. ParamEyeLOpen/ROpen = -1 on Cry;
                    // a short squeeze only, never obstruct the act of dressing a wound.
                    storyName = actAge < .43f ? "Tear" : "Cry";
                    storyLeft = storyRight = Window(actAge - .43f, .17f, .15f, .36f);
                    if (storyLeft > 0) { doubleAt = -90; nextBlink = Mathf.Max(nextBlink, now + .55f); }
                }
                if (reaction == Response.Tears && role == "charolic")
                {
                    // M20020/88. Native Rest_Tear has a raised left and a lower
                    // right brow. Preserve that difference through her own sad take.
                    storyName = "Forbearance/Tear";
                    int low = schema.Resolve(FacialSlot.BrowUpR);
                    if (low >= 0) target[low] *= 1f - .257f * Window(actAge, .21f, .52f, 1.33f);
                }
                if ((role == "suomi" || role == "nemesisgnosis") && reaction == Response.Tears)
                {
                    // Suomi's Cry looks down. The Gnosis form uses a held, quiet
                    // expression in T00403. The unawakened form has no Tear preset.
                    storyName = role == "suomi" ? "Cry" : "Tear";
                    if (role == "nemesisgnosis") nextGesture = Mathf.Max(nextGesture, now + .44f);
                }
                if ((cueLabel == "Freeze" && role == "andoris") || (role == "faye" &&
                    reaction == Response.Notice && actAge < .34f))
                {
                    storyName = "Freeze"; nextGesture = Mathf.Max(nextGesture, now + .45f);
                    nextFix = Mathf.Max(nextFix, now + .15f);
                }
                if (cueLabel == "Yummy" || cueLabel == "Starryeye" || cueLabel == "Sweeper" || cueLabel == "Phaetusa")
                    storyName = cueLabel;
            }
        }
    }
}
