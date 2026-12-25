using System;
using System.Threading;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public enum EAdaptiveGuardMode
    {
        Auto = 0,
        LogOnly = 1,
        Disabled = 2
    }

    /// <summary>
    /// One-way ratchet memory governor (VRAM + RAM channels, 5 s polling).
    /// NEVER downgrades visual quality, never changes texture/RT tiers, and never reads FPS.
    /// Inside a raid it only pauses optional prefetching and actively evicts idle caches once;
    /// recovery is allowed strictly outside raids after 60 s of sustained headroom.
    /// </summary>
    internal static class AdaptiveMemoryGovernor
    {
        private const float PollIntervalSec = 5.0f;
        private const int TightenSamples = 3;   // 15 s sustained low headroom
        private const int RecoverSamples = 12;  // 60 s sustained recovery outside raid
        private const ulong MinVramLowBytes = 512UL * 1024UL * 1024UL;
        private const ulong MinVramRecoverBytes = 1024UL * 1024UL * 1024UL;
        private const ulong MinRamLowBytes = 1024UL * 1024UL * 1024UL;
        private const ulong MinRamRecoverBytes = 2048UL * 1024UL * 1024UL;
        internal const long EmergencyMeshPackBudgetBytes = 16L * 1024L * 1024L;
        private const double MiB = 1024.0 * 1024.0;

        private static volatile int _mode = (int)EAdaptiveGuardMode.Auto;
        private static volatile bool _vramTightened;
        private static volatile bool _ramTightened;
        private static volatile bool _vramObservedTight;
        private static volatile bool _ramObservedTight;
        private static int _allocFailurePending;

        private static float _nextPollAt = -10f;
        private static bool _loggedInitial;
        private static bool _loggedAdapterOnce;
        private static int _vramLowStreak;
        private static int _vramRecoverStreak;
        private static int _ramLowStreak;
        private static int _ramRecoverStreak;
        private static bool _hasLastSnapshot;
        private static NativeMemorySnapshot _lastSnapshot;

        internal static EAdaptiveGuardMode Mode
        {
            get => (EAdaptiveGuardMode)_mode;
            set
            {
                int next = (int)value;
                int prev = Interlocked.Exchange(ref _mode, next);
                if (prev == next) return;
                if (value == EAdaptiveGuardMode.Disabled)
                {
                    _vramTightened = false;
                    _ramTightened = false;
                    _vramObservedTight = false;
                    _ramObservedTight = false;
                    _vramLowStreak = _vramRecoverStreak = 0;
                    _ramLowStreak = _ramRecoverStreak = 0;
                    Interlocked.Exchange(ref _allocFailurePending, 0);
                }
                else if (value == EAdaptiveGuardMode.LogOnly)
                {
                    _vramTightened = false;
                    _ramTightened = false;
                }
                else if (value == EAdaptiveGuardMode.Auto)
                {
                    _nextPollAt = 0f;
                }
            }
        }

        internal static bool VramTightened => _vramTightened;
        internal static bool RamTightened => _ramTightened;
        internal static bool IsRamEnforcedTight => Mode == EAdaptiveGuardMode.Auto && _ramTightened;
        internal static bool ShouldPauseOptionalPrefetch => Mode == EAdaptiveGuardMode.Auto && (_vramTightened || _ramTightened);

        internal static void NotifyAllocationFailure(string context = null)
        {
            var m = Mode;
            if (m == EAdaptiveGuardMode.Disabled) return;
            _vramObservedTight = true;
            if (m == EAdaptiveGuardMode.Auto)
                _vramTightened = true;
            if (Interlocked.Exchange(ref _allocFailurePending, 1) == 0)
            {
                Rendering.Plugin.Log?.LogWarning(string.Format(
                    "[PerfGuard] RT allocation failure ({0}); VRAM ratchet {1}.",
                    string.IsNullOrEmpty(context) ? "unknown" : context,
                    m == EAdaptiveGuardMode.Auto ? "TIGHTENED (prefetch paused until next scene)" : "observed (LogOnly)"));
            }
        }

        internal static void Tick(bool inBattleRaid, CharacterAudio audio)
        {
            var mode = Mode;
            if (mode == EAdaptiveGuardMode.Disabled) return;

            float now = Time.realtimeSinceStartup;
            bool allocFail = Interlocked.Exchange(ref _allocFailurePending, 0) != 0;
            if (!allocFail && now < _nextPollAt) return;
            _nextPollAt = now + PollIntervalSec;

            if (!NativeMemoryProbe.TrySampleOnMainThread(out var snap)) return;
            _lastSnapshot = snap;
            _hasLastSnapshot = true;

            if (!_loggedInitial || (snap.HasAdapterDesc && !_loggedAdapterOnce))
            {
                _loggedInitial = true;
                if (snap.HasAdapterDesc) _loggedAdapterOnce = true;
                Rendering.Plugin.Log?.LogInfo(string.Format(
                    "[PerfGuard] mode={0} dxgi={1} gpu='{2}' ded={3}MiB shr={4}MiB uma={5} sw={6} | {7}",
                    mode, NativeMemoryProbe.DxgiStatus,
                    snap.HasAdapterDesc ? snap.AdapterName : SystemInfo.graphicsDeviceName,
                    snap.HasAdapterDesc ? snap.DedicatedVramMiB : SystemInfo.graphicsMemorySize,
                    snap.SharedRamMiB, snap.IsUmaOrIgpu ? 1 : 0, snap.IsSoftware ? 1 : 0,
                    FormatLedger()));
            }

            bool enforce = mode == EAdaptiveGuardMode.Auto;

            // --- VRAM channel ---
            if (snap.HasDxgiVideo && snap.LocalBudgetBytes > 0UL)
            {
                ulong headroom = snap.LocalHeadroomBytes;
                ulong lowThresh = Math.Max(MinVramLowBytes, snap.LocalBudgetBytes / 10UL);
                ulong recThresh = Math.Max(MinVramRecoverBytes, snap.LocalBudgetBytes / 5UL);
                if (headroom < lowThresh)
                {
                    _vramLowStreak++;
                    _vramRecoverStreak = 0;
                    if (_vramLowStreak >= TightenSamples && !_vramObservedTight)
                    {
                        _vramObservedTight = true;
                        if (enforce) _vramTightened = true;
                        Rendering.Plugin.Log?.LogWarning(string.Format(
                            "[PerfGuard] VRAM headroom low for {0}s: free={1:F0}MiB use={2:F0}/{3:F0}MiB nonlocal={4:F0}MiB (thresh={5:F0}MiB) -> {6}.",
                            _vramLowStreak * (int)PollIntervalSec,
                            headroom / MiB, snap.LocalUsageBytes / MiB, snap.LocalBudgetBytes / MiB,
                            snap.NonLocalUsageBytes / MiB, lowThresh / MiB,
                            enforce ? "TIGHTENED (optional prefetch paused)" : "LogOnly"));
                    }
                    else if (enforce && _vramObservedTight && !_vramTightened && _vramLowStreak >= TightenSamples)
                    {
                        _vramTightened = true;
                    }
                }
                else
                {
                    _vramLowStreak = 0;
                    if (!inBattleRaid && (_vramObservedTight || _vramTightened) && headroom > recThresh)
                    {
                        _vramRecoverStreak++;
                        if (_vramRecoverStreak >= RecoverSamples)
                        {
                            _vramObservedTight = false;
                            _vramTightened = false;
                            _vramRecoverStreak = 0;
                            Rendering.Plugin.Log?.LogInfo(string.Format(
                                "[PerfGuard] VRAM headroom recovered outside raid for {0}s: free={1:F0}MiB -> ratchet cleared.",
                                RecoverSamples * (int)PollIntervalSec, headroom / MiB));
                        }
                    }
                    else
                    {
                        _vramRecoverStreak = 0;
                    }
                }
            }

            // --- RAM channel ---
            if (snap.HasRam && snap.TotalPhysBytes > 0UL)
            {
                ulong avail = snap.AvailPhysBytes;
                ulong lowThresh = Math.Max(MinRamLowBytes, snap.TotalPhysBytes * 8UL / 100UL);
                ulong recThresh = Math.Max(MinRamRecoverBytes, snap.TotalPhysBytes * 15UL / 100UL);
                if (avail < lowThresh)
                {
                    _ramLowStreak++;
                    _ramRecoverStreak = 0;
                    bool shouldTrigger = _ramLowStreak >= TightenSamples && (!_ramObservedTight || (enforce && !_ramTightened));
                    if (shouldTrigger)
                    {
                        _ramObservedTight = true;
                        int evicted = 0;
                        long freedBytes = 0;
                        if (enforce)
                        {
                            _ramTightened = true;
                            evicted = SkinMeshPack.TrimToBudget(EmergencyMeshPackBudgetBytes, out freedBytes);
                            audio?.ReleaseIdleRaidCache();
                        }
                        Rendering.Plugin.Log?.LogWarning(string.Format(
                            "[PerfGuard] RAM avail low for {0}s: avail={1:F0}/{2:F0}MiB load={3}% pageAvail={4:F0}MiB (thresh={5:F0}MiB) -> {6}.",
                            _ramLowStreak * (int)PollIntervalSec,
                            avail / MiB, snap.TotalPhysBytes / MiB, snap.RamLoadPercent,
                            snap.AvailPageFileBytes / MiB, lowThresh / MiB,
                            enforce ? string.Format("TIGHTENED (evicted {0} meshpacks / {1:F1}MiB + idle audio)", evicted, freedBytes / MiB) : "LogOnly"));
                    }
                }
                else
                {
                    _ramLowStreak = 0;
                    if (!inBattleRaid && (_ramObservedTight || _ramTightened) && avail > recThresh)
                    {
                        _ramRecoverStreak++;
                        if (_ramRecoverStreak >= RecoverSamples)
                        {
                            _ramObservedTight = false;
                            _ramTightened = false;
                            _ramRecoverStreak = 0;
                            Rendering.Plugin.Log?.LogInfo(string.Format(
                                "[PerfGuard] RAM avail recovered outside raid for {0}s: avail={1:F0}MiB -> ratchet cleared.",
                                RecoverSamples * (int)PollIntervalSec, avail / MiB));
                        }
                    }
                    else
                    {
                        _ramRecoverStreak = 0;
                    }
                }
            }
        }

        internal static string FormatRatchetTag()
        {
            if (Mode == EAdaptiveGuardMode.Disabled) return "off";
            if (_vramTightened || _ramTightened)
                return (_vramTightened ? "V" : "-") + "/" + (_ramTightened ? "R" : "-");
            if (_vramObservedTight || _ramObservedTight)
                return "log:" + (_vramObservedTight ? "V" : "-") + "/" + (_ramObservedTight ? "R" : "-");
            return "ok";
        }

        internal static string FormatLedger()
        {
            if (!_hasLastSnapshot)
                return "Mem(pending r=" + FormatRatchetTag() + ")";
            var s = _lastSnapshot;
            string vPart = s.HasDxgiVideo
                ? string.Format("v={0:F0}/{1:F0}nl={2:F0}", s.LocalHeadroomBytes / MiB, s.LocalBudgetBytes / MiB, s.NonLocalUsageBytes / MiB)
                : "v=n/a";
            string rPart = s.HasRam
                ? string.Format("r={0:F0}({1}%)", s.AvailPhysBytes / MiB, s.RamLoadPercent)
                : "r=n/a";
            return string.Format("Mem({0} {1} g={2})", vPart, rPart, FormatRatchetTag());
        }

        internal static void Reset()
        {
            _vramTightened = false;
            _ramTightened = false;
            _vramObservedTight = false;
            _ramObservedTight = false;
            _vramLowStreak = _vramRecoverStreak = 0;
            _ramLowStreak = _ramRecoverStreak = 0;
            _hasLastSnapshot = false;
            _loggedInitial = false;
            _loggedAdapterOnce = false;
            _nextPollAt = -10f;
            Interlocked.Exchange(ref _allocFailurePending, 0);
        }
    }
}
