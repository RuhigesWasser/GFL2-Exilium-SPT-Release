using System;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.UI;
using UnityEngine;

namespace Gfl2.Destroyer
{
    public partial class DestroyerAppearance
    {
        private ConfigurationManagerAttributes MakeCustomAttr(int order, bool isAdvanced = false)
        {
            var a = new ConfigurationManagerAttributes
            {
                Order = order,
                IsAdvanced = isAdvanced,
                ReadOnly = performanceTierConfig == null || performanceTierConfig.Value != PerformanceTier.Custom
            };
            customPerfAttrs.Add(a);
            return a;
        }

        private void RefreshCustomPerfReadOnly()
        {
            bool readOnly = performanceTierConfig == null || performanceTierConfig.Value != PerformanceTier.Custom;
            for (int i = 0; i < customPerfAttrs.Count; i++)
                customPerfAttrs[i].ReadOnly = readOnly;
        }

        private static void DrawPerformanceStatus(ConfigEntryBase entry)
        {
            if (perfStatusStyle == null)
            {
                perfStatusStyle = new GUIStyle(GUI.skin.label)
                {
                    font = WardrobeTypeface.Regular ?? GUI.skin.label.font,
                    wordWrap = true,
                    fontSize = 11,
                    richText = false
                };
            }
            GUILayout.Label(PerformanceProfile.FormatStatusLine(), perfStatusStyle, GUILayout.ExpandWidth(true));
        }

        private void BindAndInitializePerformanceProfile()
        {
            customPerfAttrs.Clear();

            // Read-only live status row at top of Performance section; CustomDrawer never writes to .cfg.
            Config.BindLocalized("Performance", "EffectiveStatus", "", new ConfigDescription(
                "当前实际生效的性能档位、硬件判定依据与内存护栏状态（只读，不写入配置文件）。",
                null,
                new ConfigurationManagerAttributes
                {
                    DispName = "当前生效状态",
                    Order = 100,
                    ReadOnly = true,
                    HideDefaultButton = true,
                    CustomDrawer = DrawPerformanceStatus
                }));

            performanceTierConfig = Config.BindLocalized("Performance", "PerformanceTier", PerformanceTier.Auto, new ConfigDescription(
                "[局间/重进战局生效] 统一性能档位：Auto（按实际 D3D11 显存/内存/分辨率自动选择，绝不按 FPS 降画质）、Low（6GB / 1080p 全低）、Balanced（8-10GB / 1080p-2K 均衡）、High（12GB+ / 2K 高帧，自机 2048 + 护航 1024）、Ultra（16GB+ / 4K 全高，全员 2048）、Custom（完全独立使用下方自定义项）。局内切换会在退出战局后统一应用。",
                null,
                new ConfigurationManagerAttributes { Order = 98 }));

            adaptiveGuardModeConfig = Config.BindLocalized("Performance", "AdaptiveMemoryGuard", EAdaptiveGuardMode.Auto, new ConfigDescription(
                "[即时生效] VRAM/RAM 单向棘轮内存护栏（每 5 秒采样，绝不修改任何画质/贴图/FPS）：Auto 仅在连续 15 秒低余量或 RT 分配失败时暂停可选预取并主动清理空闲缓存（局内单向不回弹，离局持续 60 秒恢复）；LogOnly 仅记录日志；Disabled 关闭。",
                null,
                new ConfigurationManagerAttributes { Order = 96 }));
            AdaptiveMemoryGovernor.Mode = adaptiveGuardModeConfig.Value;
            adaptiveGuardModeConfig.SettingChanged += (a, b) =>
            {
                AdaptiveMemoryGovernor.Mode = adaptiveGuardModeConfig.Value;
                Logger.LogInfo("[PerfGuard] AdaptiveMemoryGuard -> " + adaptiveGuardModeConfig.Value);
            };

            // Internal schema/migration versions (hidden from standard F12 list)
            customSchemaVersionConfig = Config.BindLocalized("Performance", "CustomSchemaVersion", 0, new ConfigDescription(
                "内部 Custom 显式快照版本号（请勿手动修改）。",
                null,
                new ConfigurationManagerAttributes { Browsable = false, IsAdvanced = true, HideDefaultButton = true }));
            legacyMigrationVersionConfig = Config.BindLocalized("Performance", "LegacyMigrationVersion", 0, new ConfigDescription(
                "内部旧配置迁移版本号（请勿手动修改）。",
                null,
                new ConfigurationManagerAttributes { Browsable = false, IsAdvanced = true, HideDefaultButton = true }));

            // Existing v1 Custom entries (keys preserved for seamless upgrade)
            selfTexEdgeConfig = Config.BindLocalized("Performance", "SelfTextureMaxEdge", 2048, new ConfigDescription(
                "[仅 Custom 生效][重进战局/换装生效] 自机（指挥官）色图线性解码上限分辨率（512/1024/2048）。",
                new AcceptableValueRange<int>(512, 2048), MakeCustomAttr(70)));
            escortTexEdgeConfig = Config.BindLocalized("Performance", "EscortTextureMaxEdge", 1024, new ConfigDescription(
                "[仅 Custom 生效][重进战局/换装生效] 己方护航人形色图线性解码上限分辨率（1024 相比 2048 可省约 792 MiB 显存）。",
                new AcceptableValueRange<int>(512, 2048), MakeCustomAttr(69)));
            enemyTexEdgeConfig = Config.BindLocalized("Performance", "EnemyTextureMaxEdge", 1024, new ConfigDescription(
                "[仅 Custom 生效][重进战局生效] 敌方杂兵贴图线性解码上限分辨率（建议 1024）。",
                new AcceptableValueRange<int>(512, 2048), MakeCustomAttr(68)));
            enableEnemyAppearancesConfig = Config.BindLocalized("Performance", "EnableEnemyAppearances", true, new ConfigDescription(
                "[仅 Custom 生效][重进战局生效] 是否启用敌方角色换肤（关闭可避免加载敌方外观包）。",
                null, MakeCustomAttr(67)));
            skipTherapistLegacySceneConfig = Config.BindLocalized("Performance", "SkipTherapistLegacyScene", true, new ConfigDescription(
                "[仅 Custom 生效][重启/重载商人生效] 访问芙洛伦（医生）3D 商人时跳过原版 205 MiB 旧诊所场景包。",
                null, MakeCustomAttr(66)));

            // Explicit v2 Custom entries so Custom has zero hidden DetectAutoTier base
            customStageMaxPixelsConfig = Config.BindLocalized("Performance", "CustomStageMaxPixels", 3686400, new ConfigDescription(
                "[仅 Custom 生效][局间/切屏生效] 主菜单舰桥与 3D 商人舞台最大像素预算（1080p=2073600，2K=3686400，4K=8294400）。",
                new AcceptableValueRange<int>(921600, 8294400), MakeCustomAttr(60, true)));
            customStageMinScaleConfig = Config.BindLocalized("Performance", "CustomStageMinScale", 0.75f, new ConfigDescription(
                "[仅 Custom 生效][局间/切屏生效] 舞台渲染最小缩放倍率。",
                new AcceptableValueRange<float>(0.5f, 1.5f), MakeCustomAttr(59, true)));
            customStageMaxScaleConfig = Config.BindLocalized("Performance", "CustomStageMaxScale", 1.0f, new ConfigDescription(
                "[仅 Custom 生效][局间/切屏生效] 舞台渲染最大缩放倍率。",
                new AcceptableValueRange<float>(0.5f, 2.0f), MakeCustomAttr(58, true)));
            customShadowDirMaxConfig = Config.BindLocalized("Performance", "CustomShadowDirMax", 2048, new ConfigDescription(
                "[仅 Custom 生效][重启生效] 角色方向光阴影图集尺寸（512/1024/2048/4096）。",
                new AcceptableValueRange<int>(512, 4096), MakeCustomAttr(57, true)));
            customShadowSpotSizeConfig = Config.BindLocalized("Performance", "CustomShadowSpotSize", 1024, new ConfigDescription(
                "[仅 Custom 生效][重启生效] 角色聚光灯阴影图集尺寸（256/512/1024/2048）。",
                new AcceptableValueRange<int>(256, 2048), MakeCustomAttr(56, true)));
            customShadowAllowNear2xConfig = Config.BindLocalized("Performance", "CustomShadowAllowNear2x", false, new ConfigDescription(
                "[仅 Custom 生效][重启生效] 允许近景阴影 2 倍超采样。",
                null, MakeCustomAttr(55, true)));
            customForceSingleFrameSunConfig = Config.BindLocalized("Performance", "CustomForceSingleFrameSun", false, new ConfigDescription(
                "[仅 Custom 生效][重进战局生效] 强制单帧日光缓冲（释放 2 张历史 RT，1440p 约省 56 MiB）。",
                null, MakeCustomAttr(54, true)));
            customEscortPhysFullDistConfig = Config.BindLocalized("Performance", "CustomEscortPhysFullDist", 14f, new ConfigDescription(
                "[仅 Custom 生效][即时生效] 护航次级物理全帧率距离（米，0 关闭）。",
                new AcceptableValueRange<float>(0f, 64f), MakeCustomAttr(53, true)));
            customEscortPhysHalfDistConfig = Config.BindLocalized("Performance", "CustomEscortPhysHalfDist", 24f, new ConfigDescription(
                "[仅 Custom 生效][即时生效] 护航次级物理半帧率距离（米，0 关闭）。",
                new AcceptableValueRange<float>(0f, 96f), MakeCustomAttr(52, true)));
            customEnemyPhysBudgetConfig = Config.BindLocalized("Performance", "CustomEnemyPhysBudget", 4, new ConfigDescription(
                "[仅 Custom 生效][即时生效] 同屏敌方次级物理最大预算人数。",
                new AcceptableValueRange<int>(0, 12), MakeCustomAttr(51, true)));
            customBridgePhysicsModeConfig = Config.BindLocalized("Performance", "CustomBridgePhysicsMode", 1, new ConfigDescription(
                "[仅 Custom 生效][即时生效] 舰桥人形物理模式（0=全 60Hz，1=副官 60Hz/护航 30Hz，2=待机静止后跳过）。",
                new AcceptableValueRange<int>(0, 2), MakeCustomAttr(50, true)));
            customSkinMeshPackMaxMiBConfig = Config.BindLocalized("Performance", "CustomSkinMeshPackMaxMiB", 128, new ConfigDescription(
                "[仅 Custom 生效][即时生效] SkinMeshPack 内存 LRU 缓存上限（MiB，调低会立即主动淘汰）。",
                new AcceptableValueRange<int>(16, 512), MakeCustomAttr(49, true)));
            customAudioCacheMaxMiBConfig = Config.BindLocalized("Performance", "CustomAudioCacheMaxMiB", 96, new ConfigDescription(
                "[仅 Custom 生效][即时生效] 语音 PCM 内存缓存上限（MiB）。",
                new AcceptableValueRange<int>(16, 256), MakeCustomAttr(48, true)));
            customLoungeRespectMipConfig = Config.BindLocalized("Performance", "CustomLoungeRespectMip", false, new ConfigDescription(
                "[仅 Custom 生效][重启/重进藏身处生效] 大宿舍 .rawtex 遵循 EFT 贴图质量 Mipmap 上限。",
                null, MakeCustomAttr(47, true)));
            customLoungeMaxAnisoConfig = Config.BindLocalized("Performance", "CustomLoungeMaxAniso", 16, new ConfigDescription(
                "[仅 Custom 生效][重启/重进藏身处生效] 大宿舍贴图最大各向异性过滤等级（1-16）。",
                new AcceptableValueRange<int>(1, 16), MakeCustomAttr(46, true)));
            customMirrorMaxPixelsConfig = Config.BindLocalized("Performance", "CustomMirrorMaxPixels", 4147200, new ConfigDescription(
                "[仅 Custom 生效][重进藏身处生效] 大宿舍镜面反射 RT 最大像素预算。",
                new AcceptableValueRange<int>(518400, 8294400), MakeCustomAttr(45, true)));
            customMirrorMsaaConfig = Config.BindLocalized("Performance", "CustomMirrorMsaa", 2, new ConfigDescription(
                "[仅 Custom 生效][重进藏身处生效] 大宿舍镜面反射 MSAA 倍数（1 或 2）。",
                new AcceptableValueRange<int>(1, 2), MakeCustomAttr(44, true)));
            customFullResidentPreloadConfig = Config.BindLocalized("Performance", "CustomFullResidentPreload", true, new ConfigDescription(
                "[仅 Custom 生效][重启/重进藏身处生效] 大宿舍居民是否启用全量预加载（ResidentLoading=Auto 时生效）。",
                null, MakeCustomAttr(43, true)));
            customOutlineMaxDistConfig = Config.BindLocalized("Performance", "CustomOutlineMaxDist", 22f, new ConfigDescription(
                "[仅 Custom 生效][即时生效] 局内非本机角色描边（GFOutline）最大光学等效距离（米，0=关闭）。",
                new AcceptableValueRange<float>(0f, 64f), MakeCustomAttr(42, true)));
            customBone2MaxDistEnemyConfig = Config.BindLocalized("Performance", "CustomBone2MaxDistEnemy", 0f, new ConfigDescription(
                "[仅 Custom 生效][即时生效] 远距敌人降级为 Bone1 蒙皮的光学等效距离（米，0=不降级）。",
                new AcceptableValueRange<float>(0f, 100f), MakeCustomAttr(41, true)));

            // Legacy entry retained to avoid BepInEx orphaned-entry warning; never overrides runtime tiers after migration.
            teammateTex1024Config = Config.BindLocalized("Performance", "TeammateTexture1024", false, new ConfigDescription(
                "[已弃用/仅用于一次性迁移] 旧版 8GB 省显存上限。升级时若原为 Auto+开启，已一次性迁移为 Custom（自机/护航 1024）；此后切回 Auto/High/Ultra 不再被此项暗中封顶。",
                null,
                new ConfigurationManagerAttributes { Order = 10, ReadOnly = true, IsAdvanced = true, HideDefaultButton = true }));

            // Attempt early DXGI adapter probe so Auto migration and boot snapshot see real dedicated VRAM / UMA.
            NativeMemoryProbe.EnsureInitializedOnMainThread(false);
            lastSettledHadDxgi = NativeMemoryProbe.HasAdapterDesc;

            RunOneTimePerformanceMigrations();
            RefreshCustomPerfReadOnly();

            // Defer display resolution settlement until EFT restores its saved resolution (not Awake's initial Screen size).
            perfResolutionSettled = false;
            PerformanceProfile.PendingApplyAfterRaid = false;
            ApplyPerformanceTierNow(true, true);

            performanceTierConfig.SettingChanged += (a, b) =>
            {
                if (suppressPerfConfigEvents) return;
                if (performanceTierConfig.Value == PerformanceTier.Custom && customSchemaVersionConfig.Value < 1)
                {
                    SnapshotIntoCustomConfig(PerformanceProfile.Current, overwriteLegacyFive: true, clampPlayableTo1024: false);
                }
                RefreshCustomPerfReadOnly();
                ApplyPerformanceTierNow(true, false);
            };

            EventHandler onCustomChanged = (a, b) =>
            {
                if (suppressPerfConfigEvents) return;
                ApplyPerformanceTierNow(false, false);
            };
            selfTexEdgeConfig.SettingChanged += onCustomChanged;
            escortTexEdgeConfig.SettingChanged += onCustomChanged;
            enemyTexEdgeConfig.SettingChanged += onCustomChanged;
            enableEnemyAppearancesConfig.SettingChanged += (a, b) =>
            {
                if (suppressPerfConfigEvents) return;
                ApplyPerformanceTierNow(false, false);
                if (!IsCurrentlyInBattleRaid()) nextRefresh = 0;
            };
            skipTherapistLegacySceneConfig.SettingChanged += onCustomChanged;
            customStageMaxPixelsConfig.SettingChanged += onCustomChanged;
            customStageMinScaleConfig.SettingChanged += onCustomChanged;
            customStageMaxScaleConfig.SettingChanged += onCustomChanged;
            customShadowDirMaxConfig.SettingChanged += onCustomChanged;
            customShadowSpotSizeConfig.SettingChanged += onCustomChanged;
            customShadowAllowNear2xConfig.SettingChanged += onCustomChanged;
            customForceSingleFrameSunConfig.SettingChanged += onCustomChanged;
            customEscortPhysFullDistConfig.SettingChanged += onCustomChanged;
            customEscortPhysHalfDistConfig.SettingChanged += onCustomChanged;
            customEnemyPhysBudgetConfig.SettingChanged += onCustomChanged;
            customBridgePhysicsModeConfig.SettingChanged += onCustomChanged;
            customSkinMeshPackMaxMiBConfig.SettingChanged += onCustomChanged;
            customAudioCacheMaxMiBConfig.SettingChanged += onCustomChanged;
            customLoungeRespectMipConfig.SettingChanged += onCustomChanged;
            customLoungeMaxAnisoConfig.SettingChanged += onCustomChanged;
            customMirrorMaxPixelsConfig.SettingChanged += onCustomChanged;
            customMirrorMsaaConfig.SettingChanged += onCustomChanged;
            customFullResidentPreloadConfig.SettingChanged += onCustomChanged;
            customOutlineMaxDistConfig.SettingChanged += onCustomChanged;
            customBone2MaxDistEnemyConfig.SettingChanged += onCustomChanged;
        }

        private void RunOneTimePerformanceMigrations()
        {
            if (legacyMigrationVersionConfig.Value < 1)
            {
                bool migrate1024 = performanceTierConfig.Value == PerformanceTier.Auto && teammateTex1024Config.Value;
                if (migrate1024)
                {
                    var basis = PerformanceProfile.PreviewAuto(Screen.width >= 800 && Screen.height >= 600);
                    SnapshotIntoCustomConfig(basis, overwriteLegacyFive: true, clampPlayableTo1024: true,
                        extraAction: () =>
                        {
                            performanceTierConfig.Value = PerformanceTier.Custom;
                            legacyMigrationVersionConfig.Value = 1;
                        });
                    Logger.LogInfo("[Performance] Migrated legacy TeammateTexture1024=true into explicit Custom preset (Self/Escort capped at 1024). Future Auto/High/Ultra selections will not be silently overridden.");
                }
                else
                {
                    bool prevSave = Config.SaveOnConfigSet;
                    suppressPerfConfigEvents = true;
                    Config.SaveOnConfigSet = false;
                    try { legacyMigrationVersionConfig.Value = 1; }
                    finally
                    {
                        suppressPerfConfigEvents = false;
                        Config.SaveOnConfigSet = prevSave;
                        if (prevSave) Config.Save();
                    }
                }
            }

            if (performanceTierConfig.Value == PerformanceTier.Custom && customSchemaVersionConfig.Value < 1)
            {
                // Upgrading a v1 Custom cfg: preserve the 5 existing Custom entries and materialize the rest from Auto once.
                var basis = PerformanceProfile.PreviewAuto(Screen.width >= 800 && Screen.height >= 600);
                SnapshotIntoCustomConfig(basis, overwriteLegacyFive: false, clampPlayableTo1024: false);
                Logger.LogInfo("[Performance] Materialized explicit Custom schema v1 snapshot (detached from hidden DetectAutoTier base).");
            }
        }

        private void SnapshotIntoCustomConfig(
            EffectivePerformanceSnapshot source,
            bool overwriteLegacyFive,
            bool clampPlayableTo1024,
            Action extraAction = null)
        {
            var c = CustomPerformanceValues.FromSnapshot(source);
            if (clampPlayableTo1024)
            {
                c.SelfColorMaxEdge = Math.Min(c.SelfColorMaxEdge, 1024);
                c.EscortColorMaxEdge = Math.Min(c.EscortColorMaxEdge, 1024);
            }
            bool prevSave = Config.SaveOnConfigSet;
            suppressPerfConfigEvents = true;
            Config.SaveOnConfigSet = false;
            try
            {
                if (overwriteLegacyFive)
                {
                    selfTexEdgeConfig.Value = c.SelfColorMaxEdge;
                    escortTexEdgeConfig.Value = c.EscortColorMaxEdge;
                    enemyTexEdgeConfig.Value = c.EnemyColorMaxEdge;
                    enableEnemyAppearancesConfig.Value = c.EnableEnemyAppearances;
                    skipTherapistLegacySceneConfig.Value = c.SkipTherapistLegacyScene;
                }
                customStageMaxPixelsConfig.Value = c.StageMaxPixels;
                customStageMinScaleConfig.Value = c.StageMinScale;
                customStageMaxScaleConfig.Value = c.StageMaxScale;
                customShadowDirMaxConfig.Value = c.ShadowDirMax;
                customShadowSpotSizeConfig.Value = c.ShadowSpotSize;
                customShadowAllowNear2xConfig.Value = c.ShadowAllowNear2x;
                customForceSingleFrameSunConfig.Value = c.ForceSingleFrameSun;
                customEscortPhysFullDistConfig.Value = c.EscortPhysicsFullDist;
                customEscortPhysHalfDistConfig.Value = c.EscortPhysicsHalfDist;
                customEnemyPhysBudgetConfig.Value = c.EnemySecondaryBudget;
                customBridgePhysicsModeConfig.Value = c.BridgePhysicsMode;
                customSkinMeshPackMaxMiBConfig.Value = c.SkinMeshPackMaxMiB;
                customAudioCacheMaxMiBConfig.Value = c.AudioCacheMaxMiB;
                customLoungeRespectMipConfig.Value = c.LoungeRespectMipmapLimit;
                customLoungeMaxAnisoConfig.Value = c.LoungeMaxAniso;
                customMirrorMaxPixelsConfig.Value = c.MirrorMaxPixels;
                customMirrorMsaaConfig.Value = c.MirrorMsaa;
                customFullResidentPreloadConfig.Value = c.FullResidentPreload;
                customOutlineMaxDistConfig.Value = c.OutlineMaxDist;
                customBone2MaxDistEnemyConfig.Value = c.Bone2MaxDistEnemy;
                customSchemaVersionConfig.Value = 1;
                extraAction?.Invoke();
            }
            finally
            {
                suppressPerfConfigEvents = false;
                Config.SaveOnConfigSet = prevSave;
                if (prevSave) Config.Save();
            }
        }

        private CustomPerformanceValues ReadCustomPerformanceValues()
        {
            return new CustomPerformanceValues
            {
                SelfColorMaxEdge = selfTexEdgeConfig.Value,
                EscortColorMaxEdge = escortTexEdgeConfig.Value,
                EnemyColorMaxEdge = enemyTexEdgeConfig.Value,
                EnableEnemyAppearances = enableEnemyAppearancesConfig.Value,
                SkipTherapistLegacyScene = skipTherapistLegacySceneConfig.Value,
                StageMaxPixels = customStageMaxPixelsConfig.Value,
                StageMinScale = customStageMinScaleConfig.Value,
                StageMaxScale = customStageMaxScaleConfig.Value,
                ShadowDirMax = customShadowDirMaxConfig.Value,
                ShadowSpotSize = customShadowSpotSizeConfig.Value,
                ShadowAllowNear2x = customShadowAllowNear2xConfig.Value,
                ForceSingleFrameSun = customForceSingleFrameSunConfig.Value,
                EscortPhysicsFullDist = customEscortPhysFullDistConfig.Value,
                EscortPhysicsHalfDist = customEscortPhysHalfDistConfig.Value,
                EnemySecondaryBudget = customEnemyPhysBudgetConfig.Value,
                BridgePhysicsMode = customBridgePhysicsModeConfig.Value,
                SkinMeshPackMaxMiB = customSkinMeshPackMaxMiBConfig.Value,
                AudioCacheMaxMiB = customAudioCacheMaxMiBConfig.Value,
                LoungeRespectMipmapLimit = customLoungeRespectMipConfig.Value,
                LoungeMaxAniso = customLoungeMaxAnisoConfig.Value,
                MirrorMaxPixels = customMirrorMaxPixelsConfig.Value,
                MirrorMsaa = customMirrorMsaaConfig.Value,
                FullResidentPreload = customFullResidentPreloadConfig.Value,
                OutlineMaxDist = customOutlineMaxDistConfig.Value,
                Bone2MaxDistEnemy = customBone2MaxDistEnemyConfig.Value
            };
        }

        private static bool IsCurrentlyInBattleRaid()
        {
            if (!Singleton<GameWorld>.Instantiated) return false;
            var w = Singleton<GameWorld>.Instance;
            return w != null && !Gfl2Cast.Is<HideoutGameWorld>(w);
        }

        private void ApplyPerformanceTierNow(bool logSummary, bool forceImmediate)
        {
            if (!forceImmediate && IsCurrentlyInBattleRaid())
            {
                if (!PerformanceProfile.PendingApplyAfterRaid)
                {
                    PerformanceProfile.PendingApplyAfterRaid = true;
                    Logger.LogInfo("[Performance] Settings change queued until leaving raid (active raid stays locked at " + PerformanceProfile.ResolvedTier + ").");
                }
                return;
            }
            int outW = perfResolutionSettled ? lastSettledScreenW : Screen.width;
            int outH = perfResolutionSettled ? lastSettledScreenH : Screen.height;
            bool changed = PerformanceProfile.Apply(
                performanceTierConfig.Value,
                ReadCustomPerformanceValues(),
                perfResolutionSettled,
                outW,
                outH);
            if (previewMaxEdge != null)
                PreviewResources.Configure(previewMaxEdge.Value);
            if (logSummary && changed)
                Logger.LogInfo("[Performance] " + PerformanceProfile.FormatSummary());
        }

        private void TrySettlePerformanceProfileAtBoundary(bool isMenuOrNoWorld)
        {
            if (performanceTierConfig == null) return;
            if (!NativeMemoryProbe.HasAdapterDesc)
                NativeMemoryProbe.EnsureInitializedOnMainThread(true);

            int sw = Screen.width;
            int sh = Screen.height;
            bool validScreen = sw >= 800 && sh >= 600;
            bool uiReady = isMenuOrNoWorld && CommonUI.Instantiated && CommonUI.Instance != null && CommonUI.Instance.MenuScreen != null;
            bool canSettle = validScreen && (uiReady || Time.realtimeSinceStartup > 8f);
            bool dxgiNewlyReady = NativeMemoryProbe.HasAdapterDesc && !lastSettledHadDxgi;
            bool resChanged = false;
            if (perfResolutionSettled && validScreen)
            {
                // Mirror BridgeSceneStage's DLSS/SSAA anti-thrash guard: ratchet upward immediately to native
                // swapchain size, and only downsize after 5 consecutive Refresh ticks (~3.25s) of the exact same
                // smaller resolution so transient internal-scale frames cannot flip 4K Auto down to High.
                if (sw > lastSettledScreenW || sh > lastSettledScreenH)
                {
                    resChanged = true;
                    pendingScreenStreak = 0;
                }
                else if (sw < lastSettledScreenW || sh < lastSettledScreenH)
                {
                    if (sw == pendingScreenW && sh == pendingScreenH)
                        pendingScreenStreak++;
                    else
                    {
                        pendingScreenW = sw;
                        pendingScreenH = sh;
                        pendingScreenStreak = 1;
                    }
                    if (pendingScreenStreak >= 5)
                    {
                        resChanged = true;
                        pendingScreenStreak = 0;
                    }
                }
                else
                {
                    pendingScreenStreak = 0;
                }
            }
            bool pending = PerformanceProfile.PendingApplyAfterRaid;

            if (!pending && !dxgiNewlyReady && !(!perfResolutionSettled && canSettle) && !resChanged)
                return;

            if (canSettle && (!perfResolutionSettled || resChanged))
            {
                perfResolutionSettled = true;
                lastSettledScreenW = sw;
                lastSettledScreenH = sh;
                pendingScreenStreak = 0;
            }
            if (NativeMemoryProbe.HasAdapterDesc)
                lastSettledHadDxgi = true;
            PerformanceProfile.PendingApplyAfterRaid = false;
            ApplyPerformanceTierNow(true, true);
        }
    }
}
