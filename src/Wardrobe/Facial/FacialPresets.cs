using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Hand-tuned GFL2 facial expression presets based on verified Mica Team BlendShape anatomy:
    ///   - Brow_In_Down_L/R  = inner brow pressed down (focus / pain frown / anger)
    ///   - Brow_Out_Down_L/R = outer brow dropped (anxious / worried / sad / downed)
    ///   - Eyes_Close_Up_L/R = lower lid raised (happy crescent ^_^ OR tight pain squeeze)
    ///   - Eyes_Close_Down_L/R = upper lid closed (blink / weak half-close / heavy pain / death)
    /// Female dolls use vivid anime theatrical weights (75%–95% raid peak);
    /// Male Commander uses a stoic masculine archetype (never anime crescent smiles).
    /// </summary>
    internal static class FacialPresets
    {
        internal struct SlotWeight
        {
            public readonly FacialSlot Slot;
            public readonly float Weight;
            public SlotWeight(FacialSlot slot, float weight) { Slot = slot; Weight = weight; }
        }

        internal sealed class Preset
        {
            public readonly FacialMood Mood;
            public readonly float AttackRate;        // exponential lerp speed when entering (higher = snappier)
            public readonly float ReleaseRate;       // exponential lerp speed when leaving
            public readonly bool SuppressSmileNoise; // zeros baked Mouth_Smile / Happy baseline noise
            public readonly bool LockEyeGazeForward; // disables non-combat eye glance during combat/pain
            public readonly LipEmotionKind LipKind;
            public readonly SlotWeight[] Weights;

            public Preset(
                FacialMood mood,
                float attackRate,
                float releaseRate,
                bool suppressSmileNoise,
                bool lockEyeGazeForward,
                LipEmotionKind lipKind,
                params SlotWeight[] weights)
            {
                Mood = mood;
                AttackRate = attackRate;
                ReleaseRate = releaseRate;
                SuppressSmileNoise = suppressSmileNoise;
                LockEyeGazeForward = lockEyeGazeForward;
                LipKind = lipKind;
                Weights = weights ?? new SlotWeight[0];
            }
        }

        private static SlotWeight W(FacialSlot s, float w) => new SlotWeight(s, w);

        private static readonly Preset[] FemalePresets = BuildFemalePresets();
        private static readonly Preset[] MalePresets = BuildMalePresets();

        internal static Preset Get(FacialArchetype archetype, FacialMood mood)
        {
            var table = archetype == FacialArchetype.MaleCommander ? MalePresets : FemalePresets;
            int idx = (int)mood;
            if (idx < 0 || idx >= table.Length || table[idx] == null)
                return table[0];
            return table[idx];
        }

        private static Preset[] BuildFemalePresets()
        {
            var p = new Preset[(int)FacialMood.DeathClosed + 1];

            p[(int)FacialMood.Neutral] = new Preset(
                FacialMood.Neutral, 6f, 5f, false, false, LipEmotionKind.Neutral);

            // Firing / engaging / tactical assault: sharp focused gaze, pressed inner brow, serious mouth
            p[(int)FacialMood.CombatFocus] = new Preset(
                FacialMood.CombatFocus, 14f, 5.5f, true, true, LipEmotionKind.Tense,
                W(FacialSlot.BrowInDownL, 76f),
                W(FacialSlot.BrowInDownR, 76f),
                W(FacialSlot.BrowDownL, 42f),
                W(FacialSlot.BrowDownR, 42f),
                W(FacialSlot.EyeGlareL, 72f),
                W(FacialSlot.EyeGlareR, 72f),
                W(FacialSlot.EyeSquintL, 38f),
                W(FacialSlot.EyeSquintR, 38f),
                W(FacialSlot.MouthAnger, 18f));

            // Lookout watch / reload / jam / stealth / low-mag: cautious alert squint
            p[(int)FacialMood.AlertTense] = new Preset(
                FacialMood.AlertTense, 12f, 5.5f, true, false, LipEmotionKind.Tense,
                W(FacialSlot.BrowInDownL, 54f),
                W(FacialSlot.BrowInDownR, 54f),
                W(FacialSlot.EyeGlareL, 34f),
                W(FacialSlot.EyeGlareR, 34f),
                W(FacialSlot.EyeSquintL, 32f),
                W(FacialSlot.EyeSquintR, 32f),
                W(FacialSlot.MouthSad, 16f));

            // Standard friendly smile (Lv1-3 Bag Open/Close, Greetings, Praise, Clear, Exfil)
            p[(int)FacialMood.FriendlySmile] = new Preset(
                FacialMood.FriendlySmile, 9f, 4.5f, false, false, LipEmotionKind.Happy,
                W(FacialSlot.BrowUpL, 18f),
                W(FacialSlot.BrowUpR, 18f),
                W(FacialSlot.EyeCloseUpL, 28f),
                W(FacialSlot.EyeCloseUpR, 28f),
                W(FacialSlot.MouthSmile, 70f),
                W(FacialSlot.MouthHappy, 22f));

            // High-affinity Lv4-5 warm radiant smile / rescue gratitude / Covenant warmth
            p[(int)FacialMood.AffectionWarm] = new Preset(
                FacialMood.AffectionWarm, 8.5f, 4.0f, false, false, LipEmotionKind.Happy,
                W(FacialSlot.BrowUpL, 24f),
                W(FacialSlot.BrowUpR, 24f),
                W(FacialSlot.EyeCloseUpL, 62f),
                W(FacialSlot.EyeCloseUpR, 62f),
                W(FacialSlot.MouthSmile, 86f),
                W(FacialSlot.MouthHappy, 42f));

            // Gentle comforting concern (empty box 3x, Commander tired/overweight, FF apology forgiven)
            p[(int)FacialMood.WarmConcern] = new Preset(
                FacialMood.WarmConcern, 9f, 4.5f, false, false, LipEmotionKind.Neutral,
                W(FacialSlot.BrowOutDownL, 38f),
                W(FacialSlot.BrowOutDownR, 38f),
                W(FacialSlot.EyeCloseUpL, 20f),
                W(FacialSlot.EyeCloseUpR, 20f),
                W(FacialSlot.MouthSmile, 48f));

            // High-energy celebration (Gold loot, multi-kill cheer, exfil final 5s)
            p[(int)FacialMood.Cheerful] = new Preset(
                FacialMood.Cheerful, 12f, 4.8f, false, false, LipEmotionKind.Happy,
                W(FacialSlot.BrowUpL, 36f),
                W(FacialSlot.BrowUpR, 36f),
                W(FacialSlot.EyeCloseUpL, 74f),
                W(FacialSlot.EyeCloseUpR, 74f),
                W(FacialSlot.MouthHappy, 76f),
                W(FacialSlot.MouthSmile, 54f));

            // Commander downed/heavy hurt/armor broken or teammate downed: vivid outer-brow worry & anxious gaze!
            p[(int)FacialMood.AnxiousWorried] = new Preset(
                FacialMood.AnxiousWorried, 16f, 5.0f, true, false, LipEmotionKind.Sad,
                W(FacialSlot.BrowOutDownL, 90f),
                W(FacialSlot.BrowOutDownR, 90f),
                W(FacialSlot.BrowInDownL, 26f),
                W(FacialSlot.BrowInDownR, 26f),
                W(FacialSlot.EyeSmallL, 36f),
                W(FacialSlot.EyeSmallR, 36f),
                W(FacialSlot.MouthSad, 74f));

            // Friendly-fire shock / enemy grenade / sudden ambush
            p[(int)FacialMood.ShockedHurt] = new Preset(
                FacialMood.ShockedHurt, 28f, 6.5f, true, true, LipEmotionKind.Pain,
                W(FacialSlot.BrowUpL, 84f),
                W(FacialSlot.BrowUpR, 84f),
                W(FacialSlot.BrowOutDownL, 28f),
                W(FacialSlot.BrowOutDownR, 28f),
                W(FacialSlot.EyeSmallL, 62f),
                W(FacialSlot.EyeSmallR, 62f),
                W(FacialSlot.MouthSurprise, 82f));

            // Protect Commander / vengeance cry: fierce protective glare & gritted teeth!
            p[(int)FacialMood.FierceProtect] = new Preset(
                FacialMood.FierceProtect, 22f, 5.5f, true, true, LipEmotionKind.Angry,
                W(FacialSlot.BrowInDownL, 94f),
                W(FacialSlot.BrowInDownR, 94f),
                W(FacialSlot.BrowDownL, 62f),
                W(FacialSlot.BrowDownR, 62f),
                W(FacialSlot.EyeGlareL, 88f),
                W(FacialSlot.EyeGlareR, 88f),
                W(FacialSlot.EyeSquintL, 54f),
                W(FacialSlot.EyeSquintR, 54f),
                W(FacialSlot.MouthAnger, 68f),
                W(FacialSlot.MouthTeethAnger, 56f));

            // Downed patient or critical HP (<42%): heavy half-closed eyelids + drooping worried brow
            p[(int)FacialMood.WeakExhausted] = new Preset(
                FacialMood.WeakExhausted, 10f, 3.8f, true, false, LipEmotionKind.Pain,
                W(FacialSlot.BrowOutDownL, 82f),
                W(FacialSlot.BrowOutDownR, 82f),
                W(FacialSlot.BrowInDownL, 30f),
                W(FacialSlot.BrowInDownR, 30f),
                W(FacialSlot.EyeCloseDownL, 50f),
                W(FacialSlot.EyeCloseDownR, 50f),
                W(FacialSlot.MouthSad, 62f),
                W(FacialSlot.MouthSurprise, 18f));

            // Acute bullet/shrapnel pain flinch! Snappy 40ms onset, tight wince squeeze
            p[(int)FacialMood.PainBurst] = new Preset(
                FacialMood.PainBurst, 34f, 7.2f, true, true, LipEmotionKind.Pain,
                W(FacialSlot.BrowInDownL, 92f),
                W(FacialSlot.BrowInDownR, 92f),
                W(FacialSlot.BrowOutDownL, 48f),
                W(FacialSlot.BrowOutDownR, 48f),
                W(FacialSlot.EyeCloseUpL, 84f),
                W(FacialSlot.EyeCloseUpR, 84f),
                W(FacialSlot.EyeCloseDownL, 58f),
                W(FacialSlot.EyeCloseDownR, 58f),
                W(FacialSlot.MouthAnger, 52f),
                W(FacialSlot.MouthSad, 54f),
                W(FacialSlot.MouthSurprise, 38f));

            // Furious shout / provocation / melee charge
            p[(int)FacialMood.AngryFierce] = new Preset(
                FacialMood.AngryFierce, 20f, 5.5f, true, true, LipEmotionKind.Angry,
                W(FacialSlot.BrowInDownL, 95f),
                W(FacialSlot.BrowInDownR, 95f),
                W(FacialSlot.BrowDownL, 65f),
                W(FacialSlot.BrowDownR, 65f),
                W(FacialSlot.EyeGlareL, 86f),
                W(FacialSlot.EyeGlareR, 86f),
                W(FacialSlot.MouthAnger, 80f),
                W(FacialSlot.MouthTeethAnger, 64f));

            // Shy soft warmth (Lounge gift/vow & F12 audition)
            p[(int)FacialMood.ShyWarm] = new Preset(
                FacialMood.ShyWarm, 8f, 4.2f, false, false, LipEmotionKind.Happy,
                W(FacialSlot.BrowOutDownL, 30f),
                W(FacialSlot.BrowOutDownR, 30f),
                W(FacialSlot.EyeCloseUpL, 42f),
                W(FacialSlot.EyeCloseUpR, 42f),
                W(FacialSlot.MouthSmile, 56f));

            p[(int)FacialMood.DeathClosed] = new Preset(
                FacialMood.DeathClosed, 16f, 4f, true, true, LipEmotionKind.Neutral);

            return p;
        }

        private static Preset[] BuildMalePresets()
        {
            var p = new Preset[(int)FacialMood.DeathClosed + 1];

            p[(int)FacialMood.Neutral] = new Preset(
                FacialMood.Neutral, 6f, 5f, false, false, LipEmotionKind.Neutral);

            p[(int)FacialMood.CombatFocus] = new Preset(
                FacialMood.CombatFocus, 14f, 5.5f, true, true, LipEmotionKind.Tense,
                W(FacialSlot.BrowInDownL, 82f),
                W(FacialSlot.BrowInDownR, 82f),
                W(FacialSlot.EyeGlareL, 82f),
                W(FacialSlot.EyeGlareR, 82f),
                W(FacialSlot.EyeSquintL, 40f),
                W(FacialSlot.EyeSquintR, 40f));

            p[(int)FacialMood.AlertTense] = new Preset(
                FacialMood.AlertTense, 12f, 5.5f, true, false, LipEmotionKind.Tense,
                W(FacialSlot.BrowInDownL, 58f),
                W(FacialSlot.BrowInDownR, 58f),
                W(FacialSlot.EyeGlareL, 52f),
                W(FacialSlot.EyeGlareR, 52f));

            // Male Commander: calm, subtle confident smirk (NO moe EyeCloseUp crescent)
            p[(int)FacialMood.FriendlySmile] = new Preset(
                FacialMood.FriendlySmile, 8f, 4.5f, false, false, LipEmotionKind.Neutral,
                W(FacialSlot.MouthConfidence, 48f),
                W(FacialSlot.MouthSmile, 36f));

            p[(int)FacialMood.AffectionWarm] = new Preset(
                FacialMood.AffectionWarm, 8f, 4.0f, false, false, LipEmotionKind.Happy,
                W(FacialSlot.MouthConfidence, 64f),
                W(FacialSlot.MouthSmile, 48f));

            p[(int)FacialMood.WarmConcern] = new Preset(
                FacialMood.WarmConcern, 9f, 4.5f, true, false, LipEmotionKind.Neutral,
                W(FacialSlot.BrowOutDownL, 46f),
                W(FacialSlot.BrowOutDownR, 46f),
                W(FacialSlot.BrowInDownL, 28f),
                W(FacialSlot.BrowInDownR, 28f));

            p[(int)FacialMood.Cheerful] = new Preset(
                FacialMood.Cheerful, 11f, 4.5f, false, false, LipEmotionKind.Happy,
                W(FacialSlot.BrowUpL, 22f),
                W(FacialSlot.BrowUpR, 22f),
                W(FacialSlot.MouthConfidence, 72f),
                W(FacialSlot.MouthSmile, 52f));

            p[(int)FacialMood.AnxiousWorried] = new Preset(
                FacialMood.AnxiousWorried, 16f, 5.0f, true, false, LipEmotionKind.Tense,
                W(FacialSlot.BrowInDownL, 64f),
                W(FacialSlot.BrowInDownR, 64f),
                W(FacialSlot.BrowOutDownL, 58f),
                W(FacialSlot.BrowOutDownR, 58f),
                W(FacialSlot.MouthSad, 48f));

            p[(int)FacialMood.ShockedHurt] = new Preset(
                FacialMood.ShockedHurt, 26f, 6.5f, true, true, LipEmotionKind.Pain,
                W(FacialSlot.BrowUpL, 68f),
                W(FacialSlot.BrowUpR, 68f),
                W(FacialSlot.EyeSmallL, 48f),
                W(FacialSlot.EyeSmallR, 48f),
                W(FacialSlot.MouthSurprise, 66f));

            p[(int)FacialMood.FierceProtect] = new Preset(
                FacialMood.FierceProtect, 22f, 5.5f, true, true, LipEmotionKind.Angry,
                W(FacialSlot.BrowInDownL, 95f),
                W(FacialSlot.BrowInDownR, 95f),
                W(FacialSlot.EyeGlareL, 92f),
                W(FacialSlot.EyeGlareR, 92f),
                W(FacialSlot.MouthAnger, 68f));

            p[(int)FacialMood.WeakExhausted] = new Preset(
                FacialMood.WeakExhausted, 10f, 3.8f, true, false, LipEmotionKind.Pain,
                W(FacialSlot.BrowOutDownL, 72f),
                W(FacialSlot.BrowOutDownR, 72f),
                W(FacialSlot.EyeCloseDownL, 48f),
                W(FacialSlot.EyeCloseDownR, 48f),
                W(FacialSlot.MouthSad, 52f));

            p[(int)FacialMood.PainBurst] = new Preset(
                FacialMood.PainBurst, 34f, 7.2f, true, true, LipEmotionKind.Pain,
                W(FacialSlot.BrowInDownL, 94f),
                W(FacialSlot.BrowInDownR, 94f),
                W(FacialSlot.EyeCloseDownL, 64f),
                W(FacialSlot.EyeCloseDownR, 64f),
                W(FacialSlot.EyeSquintL, 68f),
                W(FacialSlot.EyeSquintR, 68f),
                W(FacialSlot.MouthAnger, 62f),
                W(FacialSlot.MouthSad, 42f));

            p[(int)FacialMood.AngryFierce] = new Preset(
                FacialMood.AngryFierce, 20f, 5.5f, true, true, LipEmotionKind.Angry,
                W(FacialSlot.BrowInDownL, 95f),
                W(FacialSlot.BrowInDownR, 95f),
                W(FacialSlot.EyeGlareL, 92f),
                W(FacialSlot.EyeGlareR, 92f),
                W(FacialSlot.MouthAnger, 78f));

            p[(int)FacialMood.ShyWarm] = new Preset(
                FacialMood.ShyWarm, 8f, 4.2f, false, false, LipEmotionKind.Neutral,
                W(FacialSlot.MouthConfidence, 42f));

            p[(int)FacialMood.DeathClosed] = new Preset(
                FacialMood.DeathClosed, 16f, 4f, true, true, LipEmotionKind.Neutral);

            return p;
        }
    }
}
