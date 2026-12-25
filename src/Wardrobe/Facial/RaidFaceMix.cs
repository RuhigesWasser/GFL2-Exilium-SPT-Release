using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    internal static partial class FacialExpressionEngine
    {
        private sealed partial class RaidPerformance
        {
            // Match actual native shapes, never indices from a different model. A dedicated
            // vowel rig uses its original A/E/I/U/O channels. Older meshes use the local
            // jaw, rounded aperture and teeth shapes with a smaller total budget.
            private sealed class MouthMap
            {
                readonly int open, round, front, pressed, smile, teeth, oo, vowelU, tenseOpen, lowerCorner;
                readonly bool vowel, wide;
                readonly float jawScale;
                internal MouthMap(string[] names, RaidNativeFace data)
                {
                    int Find(params string[] options)
                    {
                        for (int k = 0; k < options.Length; k++)
                            for (int i = 0; i < names.Length; i++)
                                if (names[i] == options[k]) return i;
                        return -1;
                    }
                    open = Find("Mouth_HappyA", "Mouth_Happy_A_", "Mouth_Happy", "Mouth_BigMouth", "Mouth_Suprise", "Mouth_Surprise");
                    vowelU = Find("Mouth_MuaU", "Mouth_Mua_U_");
                    vowel = vowelU >= 0;
                    wide = data.WideAnger;
                    jawScale = data.Aperture > 1f ? Mathf.Clamp(Mathf.Sqrt(18f / data.Aperture), .89f, 1.16f) : 1;
                    round = Find("Mouth_O", "Mouth_Suprise", "Mouth_Surprise", "Mouth_Gasp", "Mouth_AngerO", "Mouth_Anger_O_",
                        "Mouth_BigMouth", "Mouth_Anger", "Mouth_Up", "Mouth_Happy");
                    tenseOpen = wide ? Find("Mouth_Anger") : round;
                    lowerCorner = Find("Mouth_Sad", "Mouth_Down", "Mouth_Down_");
                    oo = Find("Mouth_AngerO", "Mouth_Anger_O_", "Mouth_O");
                    front = Find("Mouth_SurpriseE", "Mouth_SupriseE", "Mouth_Surprise_E_", "Mouth_Teeth_Anger", "Mouth_Teeth_Angry",
                        "Mouth_Anger", "Mouth_Up");
                    pressed = Find("Mouth_Teeth_Anger", "Mouth_Teeth_Angry", "Mouth_Teeth_Gnash", "Mouth_Anger", "Mouth_Down");
                    smile = Find("Mouth_SmileI", "Mouth_Smile_I_", "Mouth_Teeth_Smile", "Mouth_Smile", "Mouth_Happy");
                    teeth = Find("Mouth_Teeth_Anger", "Mouth_Teeth_Angry", "Mouth_Anger", "Mouth_Angry");
                }
                internal bool IsCorner(int i) => i == lowerCorner;

                internal void RestoreNativeCorner(float[] w, RaidNativeFace data, float phase, float load, bool sad)
                {
                    // A neutral smile is baked into some meshes. Read the closed corner
                    // from that same actor's original take, even when speech owns the jaw.
                    if (lowerCorner < 0 || load < .005f || vowel) return;
                    var source = data.Take(sad ? NativeFaceTake.Sad : NativeFaceTake.Angry);
                    if (source == null) return;
                    float v = source.Channel(lowerCorner, Mathf.Repeat(phase / source.Seconds, 1));
                    w[lowerCorner] = Mathf.Max(w[lowerCorner], v * Sat(load));
                }
                static void Add(float[] w, int i, float v)
                {
                    if (i >= 0 && v > 0) w[i] += v;
                }
                internal void Rest(float[] w, float breath, float hold)
                {
                    Add(w, round >= 0 ? round : open, breath * 47f);
                    Add(w, pressed, hold * 64f);
                }
                internal void Articulate(float[] w, float aperture, float tone, float onset,
                    float focus, LipEmotionKind lip, bool male)
                {
                    if (aperture < .004f) return;
                    float level = aperture * (male ? 64 : vowel ? 84 : 73) * jawScale;
                    float friction = Sat(.62f * tone + .27f * onset);
                    float small = Sat(1 - aperture * 1.4f);
                    bool positive = lip == LipEmotionKind.Happy;
                    bool tense = lip == LipEmotionKind.Tense || lip == LipEmotionKind.Angry || focus > .73f;
                    bool hurt = lip == LipEmotionKind.Pain || lip == LipEmotionKind.Sad;
                    if (vowel)
                    {
                        float e = (tense ? .53f : .31f) * friction;
                        float i = (positive ? .33f : .14f) * friction * (.42f + small);
                        float u = small * (1 - friction) * .50f;
                        float o = (hurt || tense ? .70f : positive ? .062f : .36f) * (1 - .57f * friction) * (1 - small * .69f);
                        Add(w, open, level * Sat(1 - e - i - u - o));
                        Add(w, front, level * e);
                        Add(w, smile >= 0 ? smile : front, level * i);
                        Add(w, vowelU, level * u);
                        Add(w, oo, level * o);
                        return;
                    }
                    if (positive)
                    {
                        float s = .12f + .48f * friction;
                        Add(w, open, level * (1 - s));
                        Add(w, smile, level * s);
                    }
                    else
                    {
                        float seal = (tense ? .105f : .05f) + .52f * friction;
                        if (teeth < 0) seal = 0;
                        if (!wide && pressed == teeth && front == teeth) seal *= .76f;
                        float a = hurt || tense ? .0f : (1f - seal) * (wide ? .39f : .21f);
                        Add(w, tense || hurt ? tenseOpen : round, level * (1 - seal - a));
                        Add(w, teeth, level * seal);
                        Add(w, open >= 0 ? open : front, level * a);
                    }
                }
            }
            MouthMap mouth;
            internal byte[] articulation;
            float priorVoice, brightness, initial, voiced, accentAt = -90, shortLevel;
            static float Energy(byte[] a, float seconds, float fallback)
            {
                if (a == null || a.Length == 0) return fallback;
                float t = Mathf.Clamp(seconds * FacialLipSyncEnvelope.SampleRateHz, 0, a.Length - 1);
                int i = (int)t;
                return (a[i] + (a[Math.Min(a.Length - 1, i + 1)] - a[i]) * (t - i)) * (1f / 255f);
            }

            void Speak(ActorFacialState st, float now, float dt)
            {
                float age = now - st.VoiceStartedAt;
                bool speaking = age >= 0 && now < st.VoiceEndAt;
                float before = 0, after = 0, mid = 0, raw = 0;
                if (speaking)
                {
                    raw = FacialLipSyncEnvelope.Sample(st.VoiceEnvelope, age + .023f, st.VoiceDuration);
                    before = Energy(st.VoiceEnvelope, age - .075f, priorVoice);
                    mid = Energy(st.VoiceEnvelope, age + .085f, raw);
                    after = Energy(st.VoiceEnvelope, age + .155f, raw);
                    float tone = Energy(articulation, age + .025f, .24f + .32f * raw);
                    brightness = Follow(brightness, tone, dt, .037f, .073f);
                    // Look ahead to the start of a stressed group of syllables. A falling
                    // syllable or a brief consonant cannot repeatedly trigger the brow.
                    if (now >= nextEmphasis && (mid > .47f || after > .54f) &&
                        (mid - before > .155f || after - shortLevel > .23f || now - accentAt > .92f))
                    {
                        emphasis = Sat(.27f + .44f * Mathf.Max(mid, after) + .49f * Mathf.Max(0, mid - before));
                        accentAt = now;
                        nextEmphasis = now + Roll(.31f, .56f);
                        if (Roll(0, 1) < .4f) accentSide = -accentSide;
                    }
                }
                initial = Follow(initial, Sat((raw - priorVoice) * 2.75f), dt, .028f, .078f);
                priorVoice = raw;
                shortLevel = Follow(shortLevel, mid, dt, .145f, .17f);
                lineLift = emphasis * Window(now - accentAt, .111f, .063f, .36f);
                voiceStress = Follow(voiceStress, Sat(.67f * shortLevel + .54f * lineLift), dt, .09f, .24f);
                voiced = Follow(voiced, raw, dt, .023f, .047f);
                if (!speaking && voiced < .005f) voiced = 0;
                st.SmoothedLipOpen = FacialConfig.LipSyncEnabled ? voiced : 0;
                talk = Follow(talk, Sat(st.SmoothedLipOpen * 2.85f), dt, .028f, .076f);
            }

            void Eyelid(FacialSlot upperSlot, FacialSlot lowerSlot, FacialSlot glareSlot,
                FacialSlot narrowSlot, float shut, bool sight)
            {
                int upper = schema.Resolve(upperSlot), lower = schema.Resolve(lowerSlot);
                if (upper < 0 || lower < 0) return;
                float limit = schema.SafeMaxBlinkWeight;
                float up = final[upper], down = final[lower];
                if (protectedEyes)
                {
                    if (persona == null || eyeIndex < 0 || reveal <= 0)
                    {
                        final[upper] = neutral[upper]; final[lower] = neutral[lower];
                    }
                    return;
                }
                float scopeW = sight ? closeScope : 0;
                float closure = Mathf.Max(shut, scopeW * .965f);
                float keep = 1 - closure;
                float room = Mathf.Max(.05f, up + down);
                float reserve = (sight ? 1f : 1f - .52f * closeScope);
                float scale = Mathf.Min(1, limit * .936f * reserve / room);
                final[upper] = Mathf.Min(limit, up * keep * scale + closure * limit);
                final[lower] = Mathf.Min(limit, down * keep * scale);
                int glare = schema.Resolve(glareSlot);
                int narrow = schema.Resolve(narrowSlot);
                // Shared eyelid channels are attenuated once, per-side channels independently.
                if (glare >= 0 && (glareSlot == FacialSlot.EyeGlareL || glare != schema.Resolve(FacialSlot.EyeGlareL)))
                    final[glare] *= glare == schema.Resolve(FacialSlot.EyeGlareR) && glare == schema.Resolve(FacialSlot.EyeGlareL)
                        ? (1 - shut) * (1 - .52f * closeScope) : keep;
                if (narrow >= 0 && (narrowSlot == FacialSlot.EyeSquintL || narrow != schema.Resolve(FacialSlot.EyeSquintL)))
                    final[narrow] *= narrow == schema.Resolve(FacialSlot.EyeSquintL) && narrow == schema.Resolve(FacialSlot.EyeSquintR)
                        ? (1 - shut) * (1 - .52f * closeScope) : keep;
            }

            void FinishFace(ActorFacialState st, FacialMood mood, float now, float dt)
            {
                float intensity = FacialConfig.Intensity;
                bool immediate = now - shot < .17f || now - impact < .11f;
                float moodRise = immediate ? .043f : .074f;
                float mouthSum = 0f;
                for (int i = 0; i < target.Length; ++i)
                {
                    float v = Mathf.Clamp(neutral[i] + (target[i] - neutral[i]) * intensity, 0, 100);
                    bool lower = schema.IsMouthChannel[i];
                    bool eye = schema.IsEyelidChannel[i];
                    if (persona != null && eye && protectedEyes && eyeIndex >= 0)
                        v = Mathf.Clamp(target[i], 0, 100);
                    float dtIn = lower ? .087f : eye ? .078f : moodRise;
                    float dtOut = lower ? .13f : eye ? .11f : .121f;
                    float w = Follow(smoothed[i], v, dt, dtIn, dtOut);
                    if (w < .033f) w = 0;
                    smoothed[i] = w;
                    if (lower && !(living != null && living.Corner(i)))
                        w *= 1f - (mouth.IsCorner(i) ? .33f : .74f) * talk;
                    final[i] = w;
                }
                natClosure = Mathf.Max(Read(final, FacialSlot.EyeCloseDownL), Read(final, FacialSlot.EyeCloseUpL));
                if (persona != null && partApplied)
                    natClosure = Mathf.Max(natClosure, Mathf.Max(Read(final, FacialSlot.EyeCloseDownR),
                        Read(final, FacialSlot.EyeCloseUpR)));
                Blink(now, natClosure);
                float lid = Mathf.Max(blinkValue, sustained);
                if (persona != null)
                {
                    // Compound original shapes own the lips, brows and lids together.
                    // Exchange them for a protective blink instead of adding two pairs of lids.
                    float free = Mathf.Clamp01(1f - Mathf.Max(lid, closeScope));
                    if (cryShape >= 0) final[cryShape] *= free * (1 - .7f * talk);
                    if (grievanceShape >= 0) final[grievanceShape] *= free * (1 - .62f * talk);
                    if (confidentShape >= 0) final[confidentShape] *= free * (1 - .75f * talk);
                    if (persona.Who == "mishty" && featureShape >= 0) final[featureShape] *= free * (1 - aim);
                }
                Eyelid(FacialSlot.EyeCloseDownL, FacialSlot.EyeCloseUpL, FacialSlot.EyeGlareL, FacialSlot.EyeSquintL, persona == null ? lid : Mathf.Max(lid, storyLeft), !shoulderLeft);
                Eyelid(FacialSlot.EyeCloseDownR, FacialSlot.EyeCloseUpR, FacialSlot.EyeGlareR, FacialSlot.EyeSquintR, persona == null ? lid : Mathf.Max(lid, storyRight), shoulderLeft);
                int surprise = schema.Resolve(FacialSlot.EyeSmallL);
                if (surprise >= 0) final[surprise] *= protectedEyes ? 0 : (1 - lid) * (1 - closeScope * .74f);
                var speech = persona != null ? LineLip(st.VoiceLipKind) : st.VoiceLipKind;
                if (mood == FacialMood.PainBurst || critical) speech = LipEmotionKind.Pain;
                else if (FastState(mood) || mood == FacialMood.ShockedHurt) speech = LipEmotionKind.Tense;
                else if (persona != null && (reaction == Response.Tears || reaction == Response.Distress ||
                    reaction == Response.Aid || reaction == Response.Return)) speech = LipEmotionKind.Sad;
                if (living == null || !living.Speak(st, dt, speech))
                    mouth.Articulate(final, st.SmoothedLipOpen, brightness, initial, focus, speech, male);
                for (int i = 0; i < final.Length; i++)
                    if (schema.IsMouthChannel[i]) mouthSum += final[i];
                // Native voices can address several aliases of the same vertices.
                // Preserve their relative fractions in place of independent hard caps.
                float budget = male ? 102f : 105f;
                if (mouthSum > budget)
                    for (int i = 0; i < final.Length; i++)
                        if (schema.IsMouthChannel[i]) final[i] *= budget / mouthSum;
                if (persona != null) CheckAperture(st, mood);
                for (int i = 0; i < final.Length; i++)
                    final[i] = Mathf.Clamp(final[i], 0, 100);
            }
        }
    }
}
