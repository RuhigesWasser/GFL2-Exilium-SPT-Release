using System;
using System.Threading;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// Unified performance preset tiers spanning 6 GB / 1080p low-spec through 4K Ultra 60 and 2K High 120.
    /// </summary>
    public enum PerformanceTier
    {
        Auto = 0,
        Low = 1,
        Balanced = 2,
        High = 3,
        Ultra = 4,
        Custom = 5
    }

    /// <summary>
    /// Explicit, hardware-independent Custom tier settings (no hidden DetectAutoTier fallback).
    /// </summary>
    internal struct CustomPerformanceValues
    {
        public int SelfColorMaxEdge;
        public int EscortColorMaxEdge;
        public int EnemyColorMaxEdge;
        public bool EnableEnemyAppearances;
        public bool SkipTherapistLegacyScene;
        public int StageMaxPixels;
        public float StageMinScale;
        public float StageMaxScale;
        public int ShadowDirMax;
        public int ShadowSpotSize;
        public bool ShadowAllowNear2x;
        public bool ForceSingleFrameSun;
        public float EscortPhysicsFullDist;
        public float EscortPhysicsHalfDist;
        public int EnemySecondaryBudget;
        public int BridgePhysicsMode;
        public int SkinMeshPackMaxMiB;
        public int AudioCacheMaxMiB;
        public bool LoungeRespectMipmapLimit;
        public int LoungeMaxAniso;
        public int MirrorMaxPixels;
        public int MirrorMsaa;
        public bool FullResidentPreload;
        public float OutlineMaxDist;
        public float Bone2MaxDistEnemy;

        internal static CustomPerformanceValues FromSnapshot(EffectivePerformanceSnapshot s)
        {
            return new CustomPerformanceValues
            {
                SelfColorMaxEdge = s.SelfColorMaxEdge,
                EscortColorMaxEdge = s.EscortColorMaxEdge,
                EnemyColorMaxEdge = s.EnemyColorMaxEdge,
                EnableEnemyAppearances = s.EnableEnemyAppearances,
                SkipTherapistLegacyScene = s.SkipTherapistLegacyScene,
                StageMaxPixels = Mathf.RoundToInt(s.StageMaxPixels),
                StageMinScale = s.StageMinScale,
                StageMaxScale = s.StageMaxScale,
                ShadowDirMax = s.ShadowDirMax,
                ShadowSpotSize = s.ShadowSpotSize,
                ShadowAllowNear2x = s.ShadowAllowNear2x,
                ForceSingleFrameSun = s.ForceSingleFrameSun,
                EscortPhysicsFullDist = s.EscortPhysicsFullDistSq > 0f ? Mathf.Sqrt(s.EscortPhysicsFullDistSq) : 0f,
                EscortPhysicsHalfDist = s.EscortPhysicsHalfDistSq > 0f ? Mathf.Sqrt(s.EscortPhysicsHalfDistSq) : 0f,
                EnemySecondaryBudget = s.EnemySecondaryBudget,
                BridgePhysicsMode = s.BridgePhysicsMode,
                SkinMeshPackMaxMiB = (int)Math.Max(16L, s.SkinMeshPackMaxBytes / (1024L * 1024L)),
                AudioCacheMaxMiB = (int)Math.Max(16L, s.AudioCacheMaxBytes / (1024L * 1024L)),
                LoungeRespectMipmapLimit = s.LoungeRespectMipmapLimit,
                LoungeMaxAniso = s.LoungeMaxAniso,
                MirrorMaxPixels = Mathf.RoundToInt(s.MirrorMaxPixels),
                MirrorMsaa = s.MirrorMsaa,
                FullResidentPreload = s.FullResidentPreload,
                OutlineMaxDist = s.OutlineMaxDistSq > 0f ? Mathf.Sqrt(s.OutlineMaxDistSq) : 0f,
                Bone2MaxDistEnemy = s.Bone2MaxDistSqEnemy > 0f ? Mathf.Sqrt(s.Bone2MaxDistSqEnemy) : 0f
            };
        }
    }

    /// <summary>
    /// Immutable snapshot of resolved budgets with a monotonically increasing Generation.
    /// Published atomically via volatile reference so readers across plugins never observe partial updates.
    /// </summary>
    public sealed class EffectivePerformanceSnapshot
    {
        public int Generation { get; internal set; }
        public bool ResolutionSettled { get; internal set; }
        public PerformanceTier RequestedTier { get; internal set; }
        public PerformanceTier ResolvedTier { get; internal set; }
        public int DetectedVramMiB { get; internal set; }
        public int DetectedRamMiB { get; internal set; }
        public bool IsLowRam { get; internal set; }
        public bool IsUmaOrIgpu { get; internal set; }
        public bool IsSoftwareGpu { get; internal set; }
        public string AdapterName { get; internal set; }
        public int OutputWidth { get; internal set; }
        public int OutputHeight { get; internal set; }
        public string DecisionReason { get; internal set; }

        public int SelfColorMaxEdge { get; internal set; }
        public int EscortColorMaxEdge { get; internal set; }
        public int EnemyColorMaxEdge { get; internal set; }

        public bool EnableEnemyAppearances { get; internal set; }
        public bool DefaultEnableAnimatedTraders { get; internal set; }
        public bool SkipTherapistLegacyScene { get; internal set; }

        public float StageMaxPixels { get; internal set; }
        public float StageMinScale { get; internal set; }
        public float StageMaxScale { get; internal set; }

        public int PortraitAutoEdge { get; internal set; }
        public float PortraitArea { get; internal set; }
        public float PortraitMultiArea { get; internal set; }

        public int ShadowDirMax { get; internal set; }
        public int ShadowSpotSize { get; internal set; }
        public bool ShadowAllowNear2x { get; internal set; }

        public bool ForceSingleFrameSun { get; internal set; }

        public float EscortPhysicsFullDistSq { get; internal set; }
        public float EscortPhysicsHalfDistSq { get; internal set; }
        public int EnemySecondaryBudget { get; internal set; }

        public int BridgePhysicsMode { get; internal set; }

        public long SkinMeshPackMaxBytes { get; internal set; }
        public long AudioCacheMaxBytes { get; internal set; }
        public long AudioWarmMaxBytes { get; internal set; }

        public bool LoungeRespectMipmapLimit { get; internal set; }
        public int LoungeMaxAniso { get; internal set; }

        public float MirrorMaxPixels { get; internal set; }
        public int MirrorMsaa { get; internal set; }
        public bool FullResidentPreload { get; internal set; }

        public float OutlineMaxDistSq { get; internal set; }
        public float OutlineCrowdMaxDistSq { get; internal set; }
        public float SecondaryPassMaxDistSq { get; internal set; }
        public float SecondaryPassCrowdMaxDistSq { get; internal set; }
        public float Bone2MaxDistSqEnemy { get; internal set; }
        public float Bone2MaxDistSqEscort { get; internal set; }

        internal bool ContentEquals(EffectivePerformanceSnapshot o)
        {
            if (o == null) return false;
            return ResolutionSettled == o.ResolutionSettled
                && RequestedTier == o.RequestedTier
                && ResolvedTier == o.ResolvedTier
                && DetectedVramMiB == o.DetectedVramMiB
                && DetectedRamMiB == o.DetectedRamMiB
                && IsLowRam == o.IsLowRam
                && IsUmaOrIgpu == o.IsUmaOrIgpu
                && IsSoftwareGpu == o.IsSoftwareGpu
                && string.Equals(AdapterName, o.AdapterName, StringComparison.Ordinal)
                && OutputWidth == o.OutputWidth
                && OutputHeight == o.OutputHeight
                && string.Equals(DecisionReason, o.DecisionReason, StringComparison.Ordinal)
                && SelfColorMaxEdge == o.SelfColorMaxEdge
                && EscortColorMaxEdge == o.EscortColorMaxEdge
                && EnemyColorMaxEdge == o.EnemyColorMaxEdge
                && EnableEnemyAppearances == o.EnableEnemyAppearances
                && DefaultEnableAnimatedTraders == o.DefaultEnableAnimatedTraders
                && SkipTherapistLegacyScene == o.SkipTherapistLegacyScene
                && Mathf.Approximately(StageMaxPixels, o.StageMaxPixels)
                && Mathf.Approximately(StageMinScale, o.StageMinScale)
                && Mathf.Approximately(StageMaxScale, o.StageMaxScale)
                && PortraitAutoEdge == o.PortraitAutoEdge
                && Mathf.Approximately(PortraitArea, o.PortraitArea)
                && Mathf.Approximately(PortraitMultiArea, o.PortraitMultiArea)
                && ShadowDirMax == o.ShadowDirMax
                && ShadowSpotSize == o.ShadowSpotSize
                && ShadowAllowNear2x == o.ShadowAllowNear2x
                && ForceSingleFrameSun == o.ForceSingleFrameSun
                && Mathf.Approximately(EscortPhysicsFullDistSq, o.EscortPhysicsFullDistSq)
                && Mathf.Approximately(EscortPhysicsHalfDistSq, o.EscortPhysicsHalfDistSq)
                && EnemySecondaryBudget == o.EnemySecondaryBudget
                && BridgePhysicsMode == o.BridgePhysicsMode
                && SkinMeshPackMaxBytes == o.SkinMeshPackMaxBytes
                && AudioCacheMaxBytes == o.AudioCacheMaxBytes
                && AudioWarmMaxBytes == o.AudioWarmMaxBytes
                && LoungeRespectMipmapLimit == o.LoungeRespectMipmapLimit
                && LoungeMaxAniso == o.LoungeMaxAniso
                && Mathf.Approximately(MirrorMaxPixels, o.MirrorMaxPixels)
                && MirrorMsaa == o.MirrorMsaa
                && FullResidentPreload == o.FullResidentPreload
                && Mathf.Approximately(OutlineMaxDistSq, o.OutlineMaxDistSq)
                && Mathf.Approximately(OutlineCrowdMaxDistSq, o.OutlineCrowdMaxDistSq)
                && Mathf.Approximately(SecondaryPassMaxDistSq, o.SecondaryPassMaxDistSq)
                && Mathf.Approximately(SecondaryPassCrowdMaxDistSq, o.SecondaryPassCrowdMaxDistSq)
                && Mathf.Approximately(Bone2MaxDistSqEnemy, o.Bone2MaxDistSqEnemy)
                && Mathf.Approximately(Bone2MaxDistSqEscort, o.Bone2MaxDistSqEscort);
        }
    }

    /// <summary>
    /// Single source of truth for resolved rendering, VRAM, RAM, physics, stage, mirror, and LOD budgets.
    /// Exposed as public static properties backed by an immutable volatile snapshot so sibling plugins
    /// (MainMenuOverhaul, HideoutElmoExpansion, AnimatedTraders) read a consistent generation without
    /// extra compile-time assembly coupling. Never performs FPS-driven auto quality downgrade.
    /// </summary>
    public static class PerformanceProfile
    {
        private static volatile EffectivePerformanceSnapshot _current = BuildDefaultSnapshot();
        private static volatile bool _initialized;

        public static bool Initialized => _initialized;
        public static EffectivePerformanceSnapshot Current => _current;
        public static int Generation => _current.Generation;
        public static bool ResolutionSettled => _current.ResolutionSettled;
        public static PerformanceTier RequestedTier => _current.RequestedTier;
        public static PerformanceTier ResolvedTier => _current.ResolvedTier;
        public static int DetectedVramMiB => _current.DetectedVramMiB;
        public static int DetectedRamMiB => _current.DetectedRamMiB;
        public static bool IsLowRam => _current.IsLowRam;
        public static bool IsUmaOrIgpu => _current.IsUmaOrIgpu;
        public static bool IsSoftwareGpu => _current.IsSoftwareGpu;
        public static string AdapterName => _current.AdapterName;
        public static int OutputWidth => _current.OutputWidth;
        public static int OutputHeight => _current.OutputHeight;
        public static string DecisionReason => _current.DecisionReason;

        // ColorView linear-decode caps (px)
        public static int SelfColorMaxEdge => _current.SelfColorMaxEdge;
        public static int EscortColorMaxEdge => _current.EscortColorMaxEdge;
        public static int EnemyColorMaxEdge => _current.EnemyColorMaxEdge;

        // Feature toggles
        public static bool EnableEnemyAppearances => _current.EnableEnemyAppearances;
        public static bool DefaultEnableAnimatedTraders => _current.DefaultEnableAnimatedTraders;
        public static bool SkipTherapistLegacyScene => _current.SkipTherapistLegacyScene;

        // Menu bridge & animated trader 3D stage pixel budgets
        public static float StageMaxPixels => _current.StageMaxPixels;
        public static float StageMinScale => _current.StageMinScale;
        public static float StageMaxScale => _current.StageMaxScale;

        // Character portrait / inventory preview budgets
        public static int PortraitAutoEdge => _current.PortraitAutoEdge;
        public static float PortraitArea => _current.PortraitArea;
        public static float PortraitMultiArea => _current.PortraitMultiArea;

        // SourceShadowAtlas per-camera shadow budgets
        public static int ShadowDirMax => _current.ShadowDirMax;
        public static int ShadowSpotSize => _current.ShadowSpotSize;
        public static bool ShadowAllowNear2x => _current.ShadowAllowNear2x;

        // CameraIllumination: true releases sunFrames[1..2] (saves 56 MiB @ 1440p / 31.6 MiB @ 1080p)
        public static bool ForceSingleFrameSun => _current.ForceSingleFrameSun;

        // Secondary physics budgets (squared optical distance in meters^2; <= 0 disables)
        public static float EscortPhysicsFullDistSq => _current.EscortPhysicsFullDistSq;
        public static float EscortPhysicsHalfDistSq => _current.EscortPhysicsHalfDistSq;
        public static int EnemySecondaryBudget => _current.EnemySecondaryBudget;

        // Main menu bridge doll physics: 0 = Full 60Hz, 1 = Adjutant 60Hz / Escorts 30Hz, 2 = Skip idle after settle
        public static int BridgePhysicsMode => _current.BridgePhysicsMode;

        // Managed RAM caches
        public static long SkinMeshPackMaxBytes => _current.SkinMeshPackMaxBytes;
        public static long AudioCacheMaxBytes => _current.AudioCacheMaxBytes;
        public static long AudioWarmMaxBytes => _current.AudioWarmMaxBytes;

        // Hideout Elmo lounge .rawtex mipmap & anisotropy
        public static bool LoungeRespectMipmapLimit => _current.LoungeRespectMipmapLimit;
        public static int LoungeMaxAniso => _current.LoungeMaxAniso;

        // Hideout Elmo mirror RT & resident preload (unified across HideoutElmoExpansion)
        public static float MirrorMaxPixels => _current.MirrorMaxPixels;
        public static int MirrorMsaa => _current.MirrorMsaa;
        public static bool FullResidentPreload => _current.FullResidentPreload;

        // Raid non-local outline / secondary pass / Bone1 LOD squared optical distances (<= 0 disables feature/downgrade)
        public static float OutlineMaxDistSq => _current.OutlineMaxDistSq;
        public static float OutlineCrowdMaxDistSq => _current.OutlineCrowdMaxDistSq;
        public static float SecondaryPassMaxDistSq => _current.SecondaryPassMaxDistSq;
        public static float SecondaryPassCrowdMaxDistSq => _current.SecondaryPassCrowdMaxDistSq;
        public static float Bone2MaxDistSqEnemy => _current.Bone2MaxDistSqEnemy;
        public static float Bone2MaxDistSqEscort => _current.Bone2MaxDistSqEscort;

        internal static bool PendingApplyAfterRaid { get; set; }

        public static PerformanceTier DetectAutoTier(int vramMiB, int screenWidth, int screenHeight)
        {
            return DetectAutoTier(vramMiB, false, false, screenWidth, screenHeight, out _);
        }

        public static PerformanceTier DetectAutoTier(
            int vramMiB,
            bool isUmaOrIgpu,
            bool isSoftware,
            int screenWidth,
            int screenHeight,
            out string reason)
        {
            if (isSoftware)
            {
                reason = "software-gpu";
                return PerformanceTier.Low;
            }
            if (isUmaOrIgpu)
            {
                reason = "uma-igpu";
                return PerformanceTier.Low;
            }
            // Avoid exact nominal powers of two (e.g. 6144/8192/12288/16384); WDDM reports slightly below.
            if (vramMiB <= 0 || vramMiB < 7168)
            {
                reason = "vram<7GiB";
                return PerformanceTier.Low;
            }
            if (vramMiB < 11264)
            {
                reason = "vram<11GiB";
                return PerformanceTier.Balanced;
            }
            if (vramMiB < 15000)
            {
                reason = "vram<15GiB";
                return PerformanceTier.High;
            }
            if (screenWidth <= 0 || screenHeight <= 0)
            {
                reason = "vram>=15GiB,res-pending";
                return PerformanceTier.High;
            }
            bool is4K = screenWidth >= 3200 || screenHeight >= 1800;
            reason = is4K ? "vram>=15GiB,4K" : "vram>=15GiB,<4K";
            return is4K ? PerformanceTier.Ultra : PerformanceTier.High;
        }

        private static EffectivePerformanceSnapshot BuildDefaultSnapshot()
        {
            var s = new EffectivePerformanceSnapshot
            {
                Generation = 0,
                ResolutionSettled = false,
                RequestedTier = PerformanceTier.Auto,
                ResolvedTier = PerformanceTier.High,
                AdapterName = "",
                DecisionReason = "default"
            };
            FillPresetFields(s, PerformanceTier.High, false);
            return s;
        }

        private static void QueryHardware(out int vramMiB, out int ramMiB, out bool isUma, out bool isSw, out string adapterName)
        {
            ramMiB = SystemInfo.systemMemorySize;
            if (NativeMemoryProbe.HasAdapterDesc)
            {
                vramMiB = NativeMemoryProbe.DedicatedVramMiB > 0 ? NativeMemoryProbe.DedicatedVramMiB : SystemInfo.graphicsMemorySize;
                isUma = NativeMemoryProbe.IsUmaOrIgpu;
                isSw = NativeMemoryProbe.IsSoftware;
                adapterName = string.IsNullOrEmpty(NativeMemoryProbe.AdapterName) ? SystemInfo.graphicsDeviceName : NativeMemoryProbe.AdapterName;
            }
            else
            {
                vramMiB = SystemInfo.graphicsMemorySize;
                isUma = false;
                isSw = false;
                adapterName = SystemInfo.graphicsDeviceName ?? "";
            }
        }

        internal static EffectivePerformanceSnapshot PreviewAuto(bool useCurrentScreen)
        {
            QueryHardware(out int vram, out int ram, out bool isUma, out bool isSw, out string adapterName);
            bool isLowRam = ram > 0 && ram < 20480;
            int sw = useCurrentScreen ? Screen.width : 0;
            int sh = useCurrentScreen ? Screen.height : 0;
            var tier = DetectAutoTier(vram, isUma, isSw, sw, sh, out string reason);
            var s = new EffectivePerformanceSnapshot
            {
                Generation = _current.Generation,
                ResolutionSettled = useCurrentScreen && sw >= 800 && sh >= 600,
                RequestedTier = PerformanceTier.Auto,
                ResolvedTier = tier,
                DetectedVramMiB = vram,
                DetectedRamMiB = ram,
                IsLowRam = isLowRam,
                IsUmaOrIgpu = isUma,
                IsSoftwareGpu = isSw,
                AdapterName = adapterName,
                OutputWidth = sw,
                OutputHeight = sh,
                DecisionReason = reason
            };
            FillPresetFields(s, tier, isLowRam);
            return s;
        }

        internal static bool Apply(
            PerformanceTier requested,
            CustomPerformanceValues custom,
            bool resolutionSettled,
            int outputWidth,
            int outputHeight)
        {
            QueryHardware(out int vram, out int ram, out bool isUma, out bool isSw, out string adapterName);
            bool isLowRam = ram > 0 && ram < 20480;
            int sw = resolutionSettled ? outputWidth : 0;
            int sh = resolutionSettled ? outputHeight : 0;

            var next = new EffectivePerformanceSnapshot
            {
                ResolutionSettled = resolutionSettled,
                RequestedTier = requested,
                DetectedVramMiB = vram,
                DetectedRamMiB = ram,
                IsLowRam = isLowRam,
                IsUmaOrIgpu = isUma,
                IsSoftwareGpu = isSw,
                AdapterName = adapterName,
                OutputWidth = outputWidth,
                OutputHeight = outputHeight
            };

            if (requested == PerformanceTier.Custom)
            {
                next.ResolvedTier = PerformanceTier.Custom;
                next.DecisionReason = "custom-explicit";
                FillCustomFields(next, custom);
            }
            else
            {
                PerformanceTier effective;
                string reason;
                if (requested == PerformanceTier.Auto)
                {
                    effective = DetectAutoTier(vram, isUma, isSw, sw, sh, out reason);
                }
                else
                {
                    effective = requested;
                    reason = "manual";
                }
                next.ResolvedTier = effective;
                next.DecisionReason = reason + (isLowRam ? "+lowRam" : "");
                FillPresetFields(next, effective, isLowRam);
            }

            var prev = _current;
            bool changed = !_initialized || !next.ContentEquals(prev);
            next.Generation = changed ? prev.Generation + 1 : prev.Generation;
            if (!changed) return false;

            _current = next;

            Rendering.NativeLibrary.SelfColorMaxEdge = next.SelfColorMaxEdge;
            Rendering.NativeLibrary.EscortColorMaxEdge = next.EscortColorMaxEdge;
            Rendering.NativeLibrary.EnemyColorMaxEdge = next.EnemyColorMaxEdge;
            Rendering.NativeLibrary.CapPlayableColorTo1024 = next.SelfColorMaxEdge <= 1024 && next.EscortColorMaxEdge <= 1024;
            Rendering.SourceShadowAtlas.DirMaxSize = next.ShadowDirMax;
            Rendering.SourceShadowAtlas.SpotSize = next.ShadowSpotSize;
            Rendering.SourceShadowAtlas.AllowNear2x = next.ShadowAllowNear2x;
            Interlocked.Exchange(ref SkinMeshPack.MaxCachedBytes, next.SkinMeshPackMaxBytes);
            SkinMeshPack.TrimToBudget();
            CharacterAudio.MaxCacheBytes = next.AudioCacheMaxBytes;
            _initialized = true;
            return true;
        }

        private static void FillPresetFields(EffectivePerformanceSnapshot s, PerformanceTier effective, bool isLowRam)
        {
            switch (effective)
            {
                case PerformanceTier.Low:
                    s.SelfColorMaxEdge = 1024;
                    s.EscortColorMaxEdge = 512;
                    s.EnemyColorMaxEdge = 512;
                    s.EnableEnemyAppearances = false;
                    s.DefaultEnableAnimatedTraders = false;
                    s.SkipTherapistLegacyScene = true;
                    s.StageMaxPixels = 2073600f; // 1920x1080
                    s.StageMinScale = 0.5f;
                    s.StageMaxScale = 1.0f;
                    s.PortraitAutoEdge = 1920;
                    s.PortraitArea = 2073600f;
                    s.PortraitMultiArea = 1048576f;
                    s.ShadowDirMax = 1024;
                    s.ShadowSpotSize = 512;
                    s.ShadowAllowNear2x = false;
                    s.ForceSingleFrameSun = true;
                    s.EscortPhysicsFullDistSq = 0f;
                    s.EscortPhysicsHalfDistSq = 0f;
                    s.EnemySecondaryBudget = 0;
                    s.BridgePhysicsMode = 2;
                    s.SkinMeshPackMaxBytes = 32L * 1024L * 1024L;
                    s.AudioCacheMaxBytes = 32L * 1024L * 1024L;
                    s.AudioWarmMaxBytes = 0L;
                    s.LoungeRespectMipmapLimit = true;
                    s.LoungeMaxAniso = 4;
                    s.MirrorMaxPixels = 1440000f; // 1600x900
                    s.MirrorMsaa = 1;
                    s.FullResidentPreload = false;
                    s.OutlineMaxDistSq = 0f;
                    s.OutlineCrowdMaxDistSq = 0f;
                    s.SecondaryPassMaxDistSq = 144f; // 12m
                    s.SecondaryPassCrowdMaxDistSq = 64f; // 8m
                    s.Bone2MaxDistSqEnemy = 400f; // 20m -> Bone1
                    s.Bone2MaxDistSqEscort = 900f; // 30m -> Bone1
                    break;

                case PerformanceTier.Balanced:
                    s.SelfColorMaxEdge = 1024;
                    s.EscortColorMaxEdge = 1024;
                    s.EnemyColorMaxEdge = 1024;
                    s.EnableEnemyAppearances = true;
                    s.DefaultEnableAnimatedTraders = true;
                    s.SkipTherapistLegacyScene = true;
                    s.StageMaxPixels = 2073600f; // 1920x1080 (eliminates 8 GB 2K supersampling)
                    s.StageMinScale = 0.5f;
                    s.StageMaxScale = 1.0f;
                    s.PortraitAutoEdge = 1920;
                    s.PortraitArea = 2073600f;
                    s.PortraitMultiArea = 1474560f;
                    s.ShadowDirMax = 1024;
                    s.ShadowSpotSize = 512;
                    s.ShadowAllowNear2x = false;
                    s.ForceSingleFrameSun = false;
                    s.EscortPhysicsFullDistSq = 100f; // 10m
                    s.EscortPhysicsHalfDistSq = 400f; // 20m
                    s.EnemySecondaryBudget = 2;
                    s.BridgePhysicsMode = 1;
                    s.SkinMeshPackMaxBytes = 48L * 1024L * 1024L;
                    s.AudioCacheMaxBytes = 48L * 1024L * 1024L;
                    s.AudioWarmMaxBytes = 8L * 1024L * 1024L;
                    s.LoungeRespectMipmapLimit = true;
                    s.LoungeMaxAniso = 8;
                    s.MirrorMaxPixels = 2304000f; // ~2024x1138
                    s.MirrorMsaa = 1;
                    s.FullResidentPreload = false;
                    s.OutlineMaxDistSq = 256f; // 16m
                    s.OutlineCrowdMaxDistSq = 144f; // 12m
                    s.SecondaryPassMaxDistSq = 324f; // 18m
                    s.SecondaryPassCrowdMaxDistSq = 196f; // 14m
                    s.Bone2MaxDistSqEnemy = 900f; // 30m -> Bone1
                    s.Bone2MaxDistSqEscort = 0f;
                    break;

                case PerformanceTier.Ultra:
                    s.SelfColorMaxEdge = 2048;
                    s.EscortColorMaxEdge = 2048;
                    s.EnemyColorMaxEdge = 1024;
                    s.EnableEnemyAppearances = true;
                    s.DefaultEnableAnimatedTraders = true;
                    s.SkipTherapistLegacyScene = false;
                    s.StageMaxPixels = 8294400f; // 3840x2160
                    s.StageMinScale = 1.0f;
                    s.StageMaxScale = 1.5f;
                    s.PortraitAutoEdge = 4096;
                    s.PortraitArea = 8294400f;
                    s.PortraitMultiArea = 3686400f;
                    s.ShadowDirMax = 2048;
                    s.ShadowSpotSize = 1024;
                    s.ShadowAllowNear2x = true;
                    s.ForceSingleFrameSun = false;
                    s.EscortPhysicsFullDistSq = 256f; // 16m
                    s.EscortPhysicsHalfDistSq = 1024f; // 32m
                    s.EnemySecondaryBudget = 5;
                    s.BridgePhysicsMode = 0;
                    s.SkinMeshPackMaxBytes = 160L * 1024L * 1024L;
                    s.AudioCacheMaxBytes = 96L * 1024L * 1024L;
                    s.AudioWarmMaxBytes = 24L * 1024L * 1024L;
                    s.LoungeRespectMipmapLimit = false;
                    s.LoungeMaxAniso = 16;
                    s.MirrorMaxPixels = 8294400f; // 3840x2160
                    s.MirrorMsaa = 2;
                    s.FullResidentPreload = true;
                    s.OutlineMaxDistSq = 484f; // 22m
                    s.OutlineCrowdMaxDistSq = 256f; // 16m
                    s.SecondaryPassMaxDistSq = 576f; // 24m
                    s.SecondaryPassCrowdMaxDistSq = 324f; // 18m
                    s.Bone2MaxDistSqEnemy = 0f;
                    s.Bone2MaxDistSqEscort = 0f;
                    break;

                case PerformanceTier.High:
                default:
                    // 2K high-framerate profile: crisp 2048 self, 1024 escorts (~792 MiB VRAM saved), no wasted 4K menu SSAA.
                    s.SelfColorMaxEdge = 2048;
                    s.EscortColorMaxEdge = 1024;
                    s.EnemyColorMaxEdge = 1024;
                    s.EnableEnemyAppearances = true;
                    s.DefaultEnableAnimatedTraders = true;
                    s.SkipTherapistLegacyScene = true;
                    s.StageMaxPixels = 3686400f; // 2560x1440
                    s.StageMinScale = 0.75f;
                    s.StageMaxScale = 1.0f;
                    s.PortraitAutoEdge = 2560;
                    s.PortraitArea = 3686400f;
                    s.PortraitMultiArea = 2304000f;
                    s.ShadowDirMax = 2048;
                    s.ShadowSpotSize = 1024;
                    s.ShadowAllowNear2x = false;
                    s.ForceSingleFrameSun = false;
                    s.EscortPhysicsFullDistSq = 196f; // 14m
                    s.EscortPhysicsHalfDistSq = 576f; // 24m
                    s.EnemySecondaryBudget = 4;
                    s.BridgePhysicsMode = 1;
                    s.SkinMeshPackMaxBytes = 128L * 1024L * 1024L;
                    s.AudioCacheMaxBytes = 96L * 1024L * 1024L;
                    s.AudioWarmMaxBytes = 16L * 1024L * 1024L;
                    s.LoungeRespectMipmapLimit = false;
                    s.LoungeMaxAniso = 16;
                    s.MirrorMaxPixels = 4147200f; // ~2715x1527
                    s.MirrorMsaa = 2;
                    s.FullResidentPreload = true;
                    s.OutlineMaxDistSq = 484f; // 22m
                    s.OutlineCrowdMaxDistSq = 256f; // 16m
                    s.SecondaryPassMaxDistSq = 576f; // 24m
                    s.SecondaryPassCrowdMaxDistSq = 324f; // 18m
                    s.Bone2MaxDistSqEnemy = 0f;
                    s.Bone2MaxDistSqEscort = 0f;
                    break;
            }

            if (isLowRam)
            {
                s.SkinMeshPackMaxBytes = Math.Min(s.SkinMeshPackMaxBytes, 48L * 1024L * 1024L);
                s.AudioCacheMaxBytes = Math.Min(s.AudioCacheMaxBytes, 48L * 1024L * 1024L);
                s.AudioWarmMaxBytes = Math.Min(s.AudioWarmMaxBytes, 8L * 1024L * 1024L);
                s.FullResidentPreload = false;
            }
        }

        private static void FillCustomFields(EffectivePerformanceSnapshot s, CustomPerformanceValues c)
        {
            // Fully deterministic from explicit Custom values — zero dependency on DetectAutoTier or GPU VRAM.
            s.SelfColorMaxEdge = ClampEdge(c.SelfColorMaxEdge);
            s.EscortColorMaxEdge = ClampEdge(c.EscortColorMaxEdge);
            s.EnemyColorMaxEdge = ClampEdge(c.EnemyColorMaxEdge);
            s.EnableEnemyAppearances = c.EnableEnemyAppearances;
            s.DefaultEnableAnimatedTraders = true;
            s.SkipTherapistLegacyScene = c.SkipTherapistLegacyScene;

            int stagePx = Mathf.Clamp(c.StageMaxPixels, 921600, 8294400);
            float minScale = Mathf.Clamp(c.StageMinScale, 0.5f, 1.5f);
            float maxScale = Mathf.Clamp(c.StageMaxScale, minScale, 2.0f);
            s.StageMaxPixels = stagePx;
            s.StageMinScale = minScale;
            s.StageMaxScale = maxScale;
            s.PortraitArea = stagePx;
            s.PortraitMultiArea = Mathf.Clamp(stagePx * 0.6f, 1048576f, 3686400f);
            s.PortraitAutoEdge = stagePx >= 7000000 ? 4096 : (stagePx >= 3000000 ? 2560 : 1920);

            s.ShadowDirMax = ClampShadow(c.ShadowDirMax, 512, 4096);
            s.ShadowSpotSize = ClampShadow(c.ShadowSpotSize, 256, 2048);
            s.ShadowAllowNear2x = c.ShadowAllowNear2x;
            s.ForceSingleFrameSun = c.ForceSingleFrameSun;

            float fullD = Mathf.Clamp(c.EscortPhysicsFullDist, 0f, 64f);
            float halfD = Mathf.Clamp(c.EscortPhysicsHalfDist, 0f, 96f);
            if (halfD > 0f && halfD < fullD) halfD = fullD;
            s.EscortPhysicsFullDistSq = fullD * fullD;
            s.EscortPhysicsHalfDistSq = halfD * halfD;
            s.EnemySecondaryBudget = Mathf.Clamp(c.EnemySecondaryBudget, 0, 12);
            s.BridgePhysicsMode = Mathf.Clamp(c.BridgePhysicsMode, 0, 2);

            int meshMiB = Mathf.Clamp(c.SkinMeshPackMaxMiB, 16, 512);
            int audioMiB = Mathf.Clamp(c.AudioCacheMaxMiB, 16, 256);
            s.SkinMeshPackMaxBytes = (long)meshMiB * 1024L * 1024L;
            s.AudioCacheMaxBytes = (long)audioMiB * 1024L * 1024L;
            s.AudioWarmMaxBytes = audioMiB >= 80 ? 16L * 1024L * 1024L : (audioMiB >= 40 ? 8L * 1024L * 1024L : 0L);

            s.LoungeRespectMipmapLimit = c.LoungeRespectMipmapLimit;
            s.LoungeMaxAniso = Mathf.Clamp(c.LoungeMaxAniso, 1, 16);
            s.MirrorMaxPixels = Mathf.Clamp(c.MirrorMaxPixels, 518400, 8294400);
            s.MirrorMsaa = c.MirrorMsaa >= 2 ? 2 : 1;
            s.FullResidentPreload = c.FullResidentPreload;

            float outD = Mathf.Clamp(c.OutlineMaxDist, 0f, 64f);
            s.OutlineMaxDistSq = outD * outD;
            s.OutlineCrowdMaxDistSq = outD > 0f ? (outD * 0.75f) * (outD * 0.75f) : 0f;
            float secD = outD > 0f ? Mathf.Max(12f, outD + 2f) : 12f;
            s.SecondaryPassMaxDistSq = secD * secD;
            s.SecondaryPassCrowdMaxDistSq = (secD * 0.75f) * (secD * 0.75f);
            float b2e = Mathf.Clamp(c.Bone2MaxDistEnemy, 0f, 100f);
            s.Bone2MaxDistSqEnemy = b2e * b2e;
            s.Bone2MaxDistSqEscort = b2e > 0f && b2e <= 20f ? 900f : 0f;
        }

        private static int ClampEdge(int edge)
        {
            if (edge <= 512) return 512;
            if (edge <= 1024) return 1024;
            return 2048;
        }

        private static int ClampShadow(int size, int min, int max)
        {
            int clamped = Mathf.Clamp(size, min, max);
            int p = min;
            while (p < clamped && p * 2 <= max) p *= 2;
            return p;
        }

        public static string FormatSummary()
        {
            var s = _current;
            return string.Format(
                "Gen={0} Tier={1}->{2} [{3}] settled={4} (GPU='{5}' VRAM={6}MiB RAM={7}MiB lowRam={8} uma={9} sw={10} out={11}x{12}) Tex={13}/{14}/{15} EnemySkin={16} StagePx={17:F0} Mirror={18:F0}/{19}x Shadow={20}/{21}(2x={22}) Sun1F={23} BridgePhys={24} OutD={25:F0}m Bone1E={26:F0}m MeshLRU={27}MiB Audio={28}MiB ResPre={29}",
                s.Generation, s.RequestedTier, s.ResolvedTier, s.DecisionReason, s.ResolutionSettled ? 1 : 0,
                s.AdapterName, s.DetectedVramMiB, s.DetectedRamMiB, s.IsLowRam ? 1 : 0, s.IsUmaOrIgpu ? 1 : 0, s.IsSoftwareGpu ? 1 : 0,
                s.OutputWidth, s.OutputHeight,
                s.SelfColorMaxEdge, s.EscortColorMaxEdge, s.EnemyColorMaxEdge,
                s.EnableEnemyAppearances ? 1 : 0,
                s.StageMaxPixels, s.MirrorMaxPixels, s.MirrorMsaa,
                s.ShadowDirMax, s.ShadowSpotSize, s.ShadowAllowNear2x ? 1 : 0,
                s.ForceSingleFrameSun ? 1 : 0, s.BridgePhysicsMode,
                s.OutlineMaxDistSq > 0f ? Mathf.Sqrt(s.OutlineMaxDistSq) : 0f,
                s.Bone2MaxDistSqEnemy > 0f ? Mathf.Sqrt(s.Bone2MaxDistSqEnemy) : 0f,
                s.SkinMeshPackMaxBytes / (1024L * 1024L),
                s.AudioCacheMaxBytes / (1024L * 1024L),
                s.FullResidentPreload ? 1 : 0);
        }

        internal static string FormatStatusLine()
        {
            var s = _current;
            bool en = ExiliumLanguage.Active;
            string pending = PendingApplyAfterRaid
                ? (en ? " | [Applies after raid]" : " | [待退出战局生效]")
                : (!s.ResolutionSettled && s.RequestedTier == PerformanceTier.Auto
                    ? (en ? " | [Waiting for menu resolution]" : " | [等待主菜单确认分辨率]") : "");
            string gpuShort = string.IsNullOrEmpty(s.AdapterName) ? "GPU" : s.AdapterName;
            return string.Format(en
                ? "Selected {0} → Active {1} (Gen {2}, {3}) | {4} {5} MiB / RAM {6} MiB / {7}×{8}\n" +
                  "Textures {9}/{10}/{11} | Stage {12:F0}px | Mirror {13:F0}px ({14}×MSAA) | Shadows {15}/{16} | Outlines {17} | Cache {18}/{19} MiB | Guard {20}{21}"
                : "已选 {0} → 生效 {1} (Gen {2}, {3}) | {4} {5} MiB / RAM {6} MiB / {7}×{8}\n" +
                  "贴图 {9}/{10}/{11} | 舞台 {12:F0}px | 镜面 {13:F0}px ({14}×MSAA) | 阴影 {15}/{16} | 描边 {17} | 缓存 {18}/{19} MiB | 护栏 {20}{21}",
                s.RequestedTier, s.ResolvedTier, s.Generation, s.DecisionReason,
                gpuShort, s.DetectedVramMiB, s.DetectedRamMiB, s.OutputWidth, s.OutputHeight,
                s.SelfColorMaxEdge, s.EscortColorMaxEdge, s.EnemyColorMaxEdge,
                s.StageMaxPixels, s.MirrorMaxPixels, s.MirrorMsaa,
                s.ShadowDirMax, s.ShadowSpotSize,
                s.OutlineMaxDistSq > 0f ? (Mathf.RoundToInt(Mathf.Sqrt(s.OutlineMaxDistSq)) + "m") : (en ? "Off" : "关"),
                s.SkinMeshPackMaxBytes / (1024L * 1024L),
                s.AudioCacheMaxBytes / (1024L * 1024L),
                AdaptiveMemoryGovernor.FormatRatchetTag(),
                pending);
        }
    }
}
