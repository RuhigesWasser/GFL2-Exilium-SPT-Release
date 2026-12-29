using System;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// ISOLATED, ZERO-RESIDUE Out-of-Raid / Refitting Room Lounge Facial Experiment Layer.
    ///
    /// Rollback guarantee:
    ///   - Turning off F12 `Facial / ExperimentalLoungeExpressions` immediately bypasses this module (0ms rollback).
    ///   - Deleting this single file cleanly removes the entire Lounge experiment without touching Raid expressions!
    ///
    /// Restraint rules (avoiding uncanny static faces during outfit browsing):
    ///   - Idle browsing does NOT distort face; retains natural `face-motion.bin` display clip & blinking.
    ///   - Only activates during active Voice Appreciation audition, Gift/Covenant vows, or Slot Deploy voices,
    ///     capped to a gentle close-up intensity (0.58x–0.72x) with real 20Hz PCM lip-sync + soft camera gaze.
    /// </summary>
    internal static class LoungeFacialExperiment
    {
        private static string activeCharId = "";
        private static string activeWavRel = "";
        private static byte[] activeEnvelope;
        private static float startedAt = -999f;
        private static float endAt = -999f;
        private static float clipDuration;
        private static FacialMood activeMood = FacialMood.Neutral;
        private static LipEmotionKind activeLipKind = LipEmotionKind.Neutral;
        private static float activeIntensityCap = 0.65f;
        private static bool activeLookAtCamera;

        internal static bool IsActiveForCharacter(string boundCharacterId)
        {
            if (!FacialConfig.ExperimentalLoungeEnabled)
                return false;
            float now = Time.unscaledTime;
            if (now >= endAt + 0.35f)
                return false;
            if (string.IsNullOrEmpty(activeCharId) || string.IsNullOrEmpty(boundCharacterId))
                return true;
            return string.Equals(activeCharId, boundCharacterId, StringComparison.OrdinalIgnoreCase);
        }

        internal static void NotifyAuditionStarted(
            string charId,
            string wavRelPath,
            float durationSec,
            string title,
            string itemId)
        {
            if (!FacialConfig.ExperimentalLoungeEnabled)
                return;

            float now = Time.unscaledTime;
            activeCharId = charId ?? "";
            activeWavRel = wavRelPath ?? "";
            clipDuration = Mathf.Clamp(durationSec, 0.30f, 22f);
            startedAt = now;
            endAt = now + clipDuration;
            FacialLipSyncEnvelope.TryGet(activeWavRel, out activeEnvelope);

            ClassifyLoungeMood(itemId, title, wavRelPath, out activeMood, out activeLipKind, out activeIntensityCap);
            activeLookAtCamera = activeMood != FacialMood.PainBurst && activeMood != FacialMood.AngryFierce;
        }

        internal static void NotifyAuditionStopped()
        {
            endAt = -999f;
            activeEnvelope = null;
            activeLookAtCamera = false;
        }

        internal static void Reset()
        {
            activeCharId = "";
            activeWavRel = "";
            activeEnvelope = null;
            startedAt = -999f;
            endAt = -999f;
            clipDuration = 0f;
            activeMood = FacialMood.Neutral;
            activeLipKind = LipEmotionKind.Neutral;
            activeLookAtCamera = false;
        }

        internal static bool TrySamplePortraitOverride(
            string boundCharacterId,
            out FacialMood mood,
            out float intensityMul,
            out float lipOpen01,
            out LipEmotionKind lipKind,
            out bool wantCameraGaze)
        {
            mood = FacialMood.Neutral;
            intensityMul = 0f;
            lipOpen01 = 0f;
            lipKind = LipEmotionKind.Neutral;
            wantCameraGaze = false;

            if (!FacialConfig.ExperimentalLoungeEnabled)
                return false;

            float now = Time.unscaledTime;
            float tailWindow = 0.45f;
            if (now < startedAt || now >= endAt + tailWindow)
                return false;

            if (!string.IsNullOrEmpty(activeCharId) && !string.IsNullOrEmpty(boundCharacterId) &&
                !string.Equals(activeCharId, boundCharacterId, StringComparison.OrdinalIgnoreCase))
                return false;

            float elapsed = now - startedAt;
            float envFade = now <= endAt
                ? 1f
                : Mathf.Clamp01(1f - (now - endAt) / tailWindow);

            mood = activeMood;
            // Restrained close-up intensity so portrait faces stay expressive without feeling distorted
            intensityMul = activeIntensityCap * envFade;
            lipKind = activeLipKind;
            lipOpen01 = (FacialConfig.LipSyncEnabled && now < endAt)
                ? FacialLipSyncEnvelope.Sample(activeEnvelope, elapsed, clipDuration)
                : 0f;
            wantCameraGaze = activeLookAtCamera && now < endAt + 0.20f;
            return true;
        }

        private static void ClassifyLoungeMood(
            string itemId,
            string title,
            string wavRel,
            out FacialMood mood,
            out LipEmotionKind lip,
            out float cap)
        {
            string probe = ((itemId ?? "") + " " + (title ?? "") + " " + (wavRel ?? "")).ToLowerInvariant();

            if (probe.Contains("vow") || probe.Contains("铭契") || probe.Contains("誓约"))
            {
                mood = FacialMood.AffectionWarm;
                lip = LipEmotionKind.Happy;
                cap = 0.72f;
                return;
            }
            if (probe.Contains("gift") || probe.Contains("馈赠") || probe.Contains("晋升") || probe.Contains("lvup"))
            {
                mood = FacialMood.FriendlySmile;
                lip = LipEmotionKind.Happy;
                cap = 0.68f;
                return;
            }
            if (probe.Contains("hurt") || probe.Contains("agony") || probe.Contains("bleed") ||
                probe.Contains("broken") || probe.Contains("负伤") || probe.Contains("重伤") || probe.Contains("倒地"))
            {
                mood = FacialMood.WeakExhausted;
                lip = LipEmotionKind.Pain;
                cap = 0.66f;
                return;
            }
            if (probe.Contains("rescue") || probe.Contains("心疼") || probe.Contains("急援") || probe.Contains("求援") || probe.Contains("关切"))
            {
                mood = FacialMood.AnxiousWorried;
                lip = LipEmotionKind.Sad;
                cap = 0.64f;
                return;
            }
            if (probe.Contains("fight") || probe.Contains("assault") || probe.Contains("protect") ||
                probe.Contains("provocation") || probe.Contains("toxic") || probe.Contains("突击") ||
                probe.Contains("交火") || probe.Contains("护主") || probe.Contains("威慑"))
            {
                mood = FacialMood.CombatFocus;
                lip = LipEmotionKind.Tense;
                cap = 0.68f;
                return;
            }
            if (probe.Contains("loot") || probe.Contains("gold") || probe.Contains("goodwork") ||
                probe.Contains("exfil") || probe.Contains("喝彩") || probe.Contains("出金") ||
                probe.Contains("归航") || probe.Contains("问候") || probe.Contains("greet") ||
                probe.Contains("thank") || probe.Contains("deploy") || probe.Contains("bag_open"))
            {
                mood = FacialMood.FriendlySmile;
                lip = LipEmotionKind.Happy;
                cap = 0.64f;
                return;
            }
            if (probe.Contains("sniper") || probe.Contains("grenade") || probe.Contains("jam") ||
                probe.Contains("reload") || probe.Contains("警戒") || probe.Contains("隐蔽") || probe.Contains("防狙"))
            {
                mood = FacialMood.AlertTense;
                lip = LipEmotionKind.Tense;
                cap = 0.62f;
                return;
            }

            // Default calm conversation in Lounge: subtle warm attentiveness
            mood = FacialMood.FriendlySmile;
            lip = LipEmotionKind.Neutral;
            cap = 0.42f;
        }
    }
}
