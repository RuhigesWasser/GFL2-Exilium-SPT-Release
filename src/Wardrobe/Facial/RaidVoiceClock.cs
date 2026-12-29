using System;
using EFT;
using UnityEngine;

namespace Gfl2.Destroyer
{
    // Optional position feedback only. Audio still owns every source and its lifetime.
    internal sealed partial class CharacterAudio
    {
        internal static AudioSource CurrentVoiceSource(Player p, AudioClip expected)
        {
            if (p == null || expected == null) return null;
            try
            {
                if (SpeechSource?.GetValue(p) is BetterSource source && source.Source1 != null &&
                    source.Source1.clip == expected) return source.Source1;
            }
            catch (Exception) { }
            return null;
        }
    }

    internal static partial class FacialExpressionEngine
    {
        internal static void TrackRaidSpeech(Player player, AudioClip clip, AudioSource direct, bool local)
        {
            // Captions also need the result of Play() when facial animation is disabled.
            if (local && player != null) VoiceSubtitleOverlay.TrackLocalPlayback(player.Speaker, clip, direct);
            if (!FacialConfig.SpokenRaidFaces || player == null || player.PlayerBody == null ||
                clip == null || !Rendering.RaidWorldReady.IsBattleRaid) return;
            if (!StatesByBody.TryGetValue(player.PlayerBody.GetInstanceID(), out var st) ||
                st.IsPortrait || st.CachedPlayer != player || (!st.IsLocal && !st.IsFriendly) ||
                st.Performance == null || st.VoiceEndAt <= Time.unscaledTime) return;
            if (local && (direct == null || direct.clip != clip))
            {
                st.Performance.StopSpeech(st, Time.unscaledTime);
                return;
            }
            st.Performance.WatchSpeech(clip, direct);
        }

        internal static void NotifyVoiceStopped(Player player, bool clearCaption = true)
        {
            if (clearCaption && player != null) VoiceSubtitleOverlay.ClearSpeaker(player.Speaker);
            if (player == null || player.PlayerBody == null || !FacialConfig.SpokenRaidFaces ||
                !Rendering.RaidWorldReady.IsBattleRaid) return;
            if (StatesByBody.TryGetValue(player.PlayerBody.GetInstanceID(), out var st) &&
                !st.IsPortrait && st.CachedPlayer == player && (st.IsFriendly || st.IsLocal))
                st.Performance?.StopSpeech(st, Time.unscaledTime);
        }

        private sealed partial class RaidPerformance
        {
            AudioClip watchedClip;
            AudioSource voiceSource;
            bool clockBound;
            int searchFrames, lastSample, stalledReads, startupReads;
            float nextSourceSearch, lastProgress, lastProgressOrigin;
            internal bool usesSampleTime => clockBound;
            internal void WatchSpeech(AudioClip clip, AudioSource source)
            {
                watchedClip = clip;
                voiceSource = source;
                clockBound = false;
                searchFrames = stalledReads = startupReads = 0;
                lastSample = -1;
                nextSourceSearch = -100;
                lastProgress = Time.unscaledTime;
            }
            void ReleaseClock()
            {
                watchedClip = null; voiceSource = null; clockBound = false;
            }

            internal void StopSpeech(ActorFacialState st, float now)
            {
                ReleaseClock();
                // No pose, weapon task, injury, contact, ally alarm or rescue is cleared.
                if (st.VoiceOwnsMood && st.EventUntil == st.LastVoiceMoodUntil)
                    st.EventUntil = Mathf.Min(now, st.EventUntil);
                if (st.GazeAtCommanderUntil == st.LastVoiceGazeUntil)
                    st.GazeAtCommanderUntil = Mathf.Min(now, st.GazeAtCommanderUntil);
                st.VoiceOwnsMood = false;
                st.VoiceEndAt = now; st.VoiceEnvelope = null;
                st.VoiceLipKind = LipEmotionKind.Neutral;
                articulation = null; emphasis = 0; lastWink = lastYawn = winkAt = -100;
                if (sceneTime == phrase && sceneCue == key) sceneTime = -100;
                if (lastClutch == phrase) lastClutch = -100;
                if (lineAction == DirectionKey.Open || lineAction == DirectionKey.Half)
                    openUntil = Mathf.Min(openUntil, now);
                meaningfulUntil = rescueLineUntil = directionEnd = -100;
                phrase = phraseEnd = -100; key = null; intent = RaidIntent.Quiet;
                lineAction = DirectionKey.None; spokenRole = null; spoken = null;
                partActive = partApplied = speechEyes = false; spokenTag = null;
                speechTurn = speechAccent = 0;
                nextFix = 0;
            }

            void SampleSpeechClock(ActorFacialState st, float now)
            {
                if (watchedClip == null) return;
                if (!FacialConfig.SpokenRaidFaces || now > st.VoiceEndAt + .52f)
                {
                    ReleaseClock(); return;
                }
                if (voiceSource == null)
                {
                    if (clockBound) { StopSpeech(st, now); return; }
                    if (now < nextSourceSearch) return;
                    nextSourceSearch = now + .076f;
                    voiceSource = CharacterAudio.CurrentVoiceSource(st.CachedPlayer, watchedClip);
                    if (voiceSource == null)
                    {
                        // Some 3D pools use one-shots with no current AudioSource.clip.
                        // Keep the exact selected clip's duration and PCM envelope.
                        if (++searchFrames >= 5 || now - st.VoiceStartedAt > .46f) ReleaseClock();
                        return;
                    }
                }
                try
                {
                    bool sameClip = voiceSource.clip == watchedClip;
                    if (!sameClip && (clockBound || st.IsLocal))
                    {
                        StopSpeech(st, now);
                        return;
                    }
                    if (!sameClip || !voiceSource.isPlaying)
                    {
                        if (Gfl2Bool.AudioListenerPause() || Time.timeScale < .001f) { startupReads = 0; return; }
                        if (clockBound || (++startupReads >= 2 && now - st.VoiceStartedAt > .24f))
                        {
                            if (clockBound || st.IsLocal) StopSpeech(st, now);
                            else ReleaseClock();
                        }
                        return;
                    }
                    startupReads = 0;
                    int at = voiceSource.timeSamples;
                    if (at < 0 || watchedClip.frequency < 1 || at >= watchedClip.samples) return;
                    if (clockBound && lastSample > at + watchedClip.frequency / 5)
                    { StopSpeech(st, now); return; }
                    float origin = now - at / (float)watchedClip.frequency;
                    bool noCursor = false;
                    if (at != lastSample)
                    {
                        lastProgressOrigin = lastSample < 0 ? st.VoiceStartedAt : origin;
                        lastProgress = now;
                        stalledReads = 0;
                    }
                    else if (!Gfl2Bool.AudioListenerPause() && Time.timeScale > .001f)
                    {
                        // One long frame immediately after Play does not mean the mixer
                        // has no cursor. Keep following the same clip across that frame.
                        // Only fall back after observing a genuinely stuck source.
                        if (++stalledReads >= 9 && now - lastProgress > .65f)
                        {
                            // Do not add the entire detection window to the voiced tail.
                            // Resume from the last advancing sample, or the original
                            // playback notification if the cursor never advanced at all.
                            noCursor = true;
                            origin = lastProgressOrigin;
                        }
                    }
                    float delta = origin - st.VoiceStartedAt;
                    lastSample = at; clockBound = true;
                    if (noCursor) ReleaseClock();
                    // Audio buffers lead or lag a single visual frame. Suppress jitter.
                    if (Mathf.Abs(delta) <= .033f) return;
                    st.VoiceStartedAt += delta; st.VoiceEndAt += delta;
                    phrase = directionAt = st.VoiceStartedAt;
                    phraseEnd = directionEnd = st.VoiceEndAt;
                    if (lineAction == DirectionKey.Open && meaningfulUntil > -1)
                    { meaningfulUntil += delta; switchedAt += delta; }
                    if (lineAction == DirectionKey.Half && rescueLineUntil > -1) rescueLineUntil += delta;
                    if (st.VoiceOwnsMood && st.EventUntil == st.LastVoiceMoodUntil)
                        st.LastVoiceMoodUntil = st.EventUntil += delta;
                }
                catch (Exception) { ReleaseClock(); }
            }
        }
    }
}
