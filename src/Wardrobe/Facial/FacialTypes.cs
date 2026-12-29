using System;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Semantic facial mood categories ordered roughly from calm/positive to acute/crisis.
    /// Also exposed as a clean read-only state for future cross-module consumers
    /// (e.g. Block D1 Radio Avatar HUD and Block G Photo Mode).
    /// </summary>
    public enum FacialMood
    {
        Neutral = 0,
        CombatFocus = 1,
        AlertTense = 2,
        FriendlySmile = 3,
        AffectionWarm = 4,
        WarmConcern = 5,
        Cheerful = 6,
        AnxiousWorried = 7,
        ShockedHurt = 8,
        FierceProtect = 9,
        WeakExhausted = 10,
        PainBurst = 11,
        AngryFierce = 12,
        ShyWarm = 13,
        DeathClosed = 14
    }

    /// <summary>
    /// Selects which mouth BlendShape family is driven by 20Hz PCM speech energy.
    /// </summary>
    internal enum LipEmotionKind
    {
        Neutral = 0,
        Happy = 1,
        Tense = 2,
        Pain = 3,
        Angry = 4,
        Sad = 5
    }

    /// <summary>
    /// F12 debug audition target selector.
    /// </summary>
    public enum FacialAuditionTarget
    {
        PortraitOrSelf = 0,
        NearestEscort = 1,
        AllVisibleDolls = 2
    }

    /// <summary>
    /// Character facial archetype (keeps Male Commander masculine & stoic while GFL2 dolls use anime theater).
    /// </summary>
    internal enum FacialArchetype
    {
        FemaleDoll = 0,
        MaleCommander = 1
    }

    /// <summary>
    /// Logical facial BlendShape slots normalized across all 173 playable skins and all 3 Mica Team naming dialects.
    /// Core slots 0..17 have verified 173/173 (100%) coverage; enhancement slots 18..26 degrade gracefully if absent.
    /// </summary>
    internal enum FacialSlot
    {
        // --- Core 18 slots (100% coverage across 173/173 playable skins) ---
        BrowInDownL = 0,
        BrowInDownR = 1,
        BrowOutDownL = 2,
        BrowOutDownR = 3,
        BrowUpL = 4,
        BrowUpR = 5,
        EyeCloseDownL = 6,
        EyeCloseDownR = 7,
        EyeCloseUpL = 8,
        EyeCloseUpR = 9,
        EyeSmallL = 10,
        EyeSmallR = 11,
        MouthHappy = 12,
        MouthSmile = 13,
        MouthSurprise = 14,
        MouthAnger = 15,
        MouthSad = 16,
        MouthOpen = 17,

        // --- Enhancement slots (optional, zero-error fallback when absent) ---
        BrowDownL = 18,
        BrowDownR = 19,
        EyeGlareL = 20,
        EyeGlareR = 21,
        EyeSquintL = 22,
        EyeSquintR = 23,
        MouthTeethAnger = 24,
        MouthOpenSmall = 25,
        MouthConfidence = 26,

        Count = 27
    }

    /// <summary>
    /// Lightweight read-only snapshot of an actor's live facial expression state.
    /// </summary>
    public struct FacialActorSnapshot
    {
        public FacialMood Mood;
        public float MoodWeight;
        public float LipOpen01;
        public bool IsSpeaking;
        public bool IsEyeGazeActive;
    }
}
