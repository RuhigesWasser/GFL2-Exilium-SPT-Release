using System;
using System.Collections.Concurrent;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Precomputes and caches compact 20Hz RMS lip-sync amplitude envelopes (`byte[]`, ~60 bytes per 3s voice clip)
    /// directly from decoded PCM samples during <see cref="VoiceBankArchive"/> / WAV loading.
    /// Completely bypasses EFT's BetterAudio spatial attenuation/pooling issues and works identically at 1m or 60m through optics!
    /// </summary>
    internal static class FacialLipSyncEnvelope
    {
        internal const float SampleRateHz = 20f;
        private const int MaxCachedEntries = 4096;

        private static readonly ConcurrentDictionary<string, byte[]> Envelopes =
            new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, byte[]> Brightness =
            new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        private static string NormalizeKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            return key.Replace('\\', '/').TrimStart('/');
        }

        internal static void ComputeAndCache(string relativeKey, float[] samples, int sampleFrames, int channels, int sampleRate)
        {
            var env = Prepare(relativeKey, samples, sampleFrames, channels, sampleRate, out var spectrum);
            if (env != null) PublishPrepared(relativeKey, env, spectrum);
        }

        // Synchronous view of the clip's own upload buffer. Only the derived
        // envelope and spectrum are stored. The caller owns its lifetime.
        internal static void ComputeAndCacheClip(string relativeKey, ReadOnlySpan<float> samples, int sampleFrames, int channels, int sampleRate)
        {
            if (string.IsNullOrEmpty(relativeKey) || sampleFrames <= 0 || channels < 1 || sampleRate < 4000) return;
            if (Envelopes.ContainsKey(NormalizeKey(relativeKey))) return;
            var env = AnalyseSpan(samples, sampleFrames, channels, sampleRate, out var spectrum);
            if (env != null) PublishPrepared(relativeKey, env, spectrum);
        }
        internal static byte[] Prepare(string relativeKey, float[] samples, int sampleFrames, int channels, int sampleRate,
            out byte[] spectrum)
        {
            spectrum = null;
            if (string.IsNullOrEmpty(relativeKey) || samples == null || sampleFrames <= 0 || channels < 1 || sampleRate < 4000)
                return null;
            if (Envelopes.ContainsKey(NormalizeKey(relativeKey))) return null;
            return Analyse(samples, sampleFrames, channels, sampleRate, out spectrum);
        }

        internal static void PublishPrepared(string relativeKey, byte[] env, byte[] spectrum)
        {
            if (env == null || env.Length == 0) return;
            string norm = NormalizeKey(relativeKey);
            if (Envelopes.ContainsKey(norm)) return;
            if (Envelopes.Count >= MaxCachedEntries) Clear();
            Brightness[norm] = spectrum;
            Envelopes[norm] = env;
        }

        internal static byte[] Articulation(string relativeKey)
        {
            if (string.IsNullOrEmpty(relativeKey)) return null;
            Brightness.TryGetValue(NormalizeKey(relativeKey), out var b);
            return b;
        }

        internal static byte[] BuildEnvelope(float[] samples, int sampleFrames, int channels, int sampleRate)
            => Analyse(samples, sampleFrames, channels, sampleRate, out _);

        private static byte[] Analyse(float[] samples, int sampleFrames, int channels, int sampleRate, out byte[] spectrum)
        {
            spectrum = null;
            if (samples == null || sampleFrames <= 0 || channels < 1 || sampleRate < 4000)
                return null;

            return AnalyseSpan(samples, sampleFrames, channels, sampleRate, out spectrum);
        }

        private static byte[] AnalyseSpan(ReadOnlySpan<float> samples, int sampleFrames, int channels, int sampleRate, out byte[] spectrum)
        {
            int bucketFrames = Mathf.Max(64, Mathf.RoundToInt(sampleRate / SampleRateHz));
            int bucketCount = Mathf.Clamp((sampleFrames + bucketFrames - 1) / bucketFrames, 1, 2400);
            float[] rawRms = new float[bucketCount];
            spectrum = new byte[bucketCount];
            float peakRms = 0.0001f;

            int totalSamples = samples.Length;
            int stride = Math.Max(1, channels);
            // Sample every 2nd frame inside each 50ms bucket (1200 samples @ 48kHz -> 600 ops, <0.02ms per clip!)
            int frameStep = sampleRate >= 32000 ? 2 : 1;

            for (int b = 0; b < bucketCount; b++)
            {
                int fStart = b * bucketFrames;
                int fEnd = Math.Min(sampleFrames, fStart + bucketFrames);
                double sumSq = 0.0, diffSq = 0.0;
                float prev = 0;
                int count = 0;
                for (int f = fStart; f < fEnd; f += frameStep)
                {
                    int idx = f * stride;
                    if (idx >= totalSamples) break;
                    float s = samples[idx];
                    sumSq += s * s;
                    float d = s - prev;
                    if (count > 0) diffSq += d * d;
                    prev = s;
                    count++;
                }
                float rms = count > 0 ? (float)Math.Sqrt(sumSq / count) : 0f;
                rawRms[b] = rms;
                // Relative high-frequency content in the same 50 ms PCM interval.
                // Used to bias narrow vs open articulation, not a phoneme classifier.
                float bright = (float)Math.Sqrt(diffSq / Math.Max(1e-8, sumSq)) *
                    (sampleRate / (24000f * frameStep));
                spectrum[b] = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01((bright - .075f) * 2.4f));
                if (rms > peakRms) peakRms = rms;
            }

            // Adaptive speech-range normalization so both soft whispers and loud shouts animate mouth cleanly
            float refCeiling = Mathf.Clamp(peakRms * 0.88f, 0.055f, 0.38f);
            float floor = Math.Min(0.007f, refCeiling * 0.08f);
            float invSpan = 1f / Math.Max(0.01f, refCeiling - floor);

            byte[] quantized = new byte[bucketCount];
            for (int b = 0; b < bucketCount; b++)
            {
                float norm = Mathf.Clamp01((rawRms[b] - floor) * invSpan);
                // Soft sqrt boost gives crisp visibility on conversational syllables while preserving pauses
                float shaped = Mathf.Pow(norm, 0.72f);
                quantized[b] = (byte)Mathf.Clamp(Mathf.RoundToInt(shaped * 255f), 0, 255);
            }
            return quantized;
        }

        internal static bool TryGet(string relativeKey, out byte[] envelope)
        {
            envelope = null;
            if (string.IsNullOrEmpty(relativeKey)) return false;
            return Envelopes.TryGetValue(NormalizeKey(relativeKey), out envelope) && envelope != null && envelope.Length > 0;
        }

        /// <summary>
        /// Zero-allocation interpolated 0..1 lip-open amplitude at <paramref name="elapsedSec"/>.
        /// Falls back to a natural syllabic cadence curve if PCM was unavailable.
        /// </summary>
        internal static float Sample(byte[] envelope, float elapsedSec, float durationSec)
        {
            if (elapsedSec < 0f || durationSec <= 0.02f || elapsedSec >= durationSec)
                return 0f;

            // Gentle fade-out in final 90ms so mouth closes cleanly at end of line
            float tailFade = durationSec - elapsedSec < 0.09f
                ? Mathf.Clamp01((durationSec - elapsedSec) / 0.09f)
                : 1f;

            if (envelope != null && envelope.Length > 0)
            {
                float pos = elapsedSec * SampleRateHz;
                int i0 = Mathf.Clamp(Mathf.FloorToInt(pos), 0, envelope.Length - 1);
                int i1 = Mathf.Min(i0 + 1, envelope.Length - 1);
                float frac = Mathf.Clamp01(pos - i0);
                float a = Mathf.Lerp(envelope[i0], envelope[i1], frac) * (1f / 255f);
                // Subtle consonant micro-cadence so sustained vowels feel organic
                float cadence = 0.84f + 0.16f * Mathf.Sin(elapsedSec * 18.5f) * Mathf.Cos(elapsedSec * 7.1f);
                return Mathf.Clamp01(a * cadence) * tailFade;
            }

            // Synthetic fallback (e.g. F12 audition test or unindexed clip)
            float wave1 = 0.5f + 0.5f * Mathf.Sin(elapsedSec * 14.5f);
            float wave2 = 0.5f + 0.5f * Mathf.Sin(elapsedSec * 6.3f + 1.1f);
            float pause = Mathf.Sin(elapsedSec * 2.1f) > -0.65f ? 1f : 0.15f;
            return Mathf.Clamp01((0.25f + 0.75f * wave1 * wave2) * pause) * tailFade;
        }

        internal static void Clear()
        {
            Envelopes.Clear();
            Brightness.Clear();
        }
    }
}
