using System;
using System.Collections.Generic;
using BepInEx.Configuration;

internal static partial class ExiliumLanguage
{
    // F12 reads public fields on tags named ConfigurationManagerAttributes each time
    // the window opens. Null fields preserve the plugin's original metadata.
    private sealed class ConfigurationManagerAttributes
    {
        internal string section, key;
        public string Description;
        public string Category;
        public string DispName;

        internal void Apply(bool english)
        {
            Description = Category = DispName = null;
            if (!english) return;
            var text = settings.Value;
            text.TryGetValue(section + "/" + key, out Description);
            text.TryGetValue("section/" + section, out Category);
            text.TryGetValue("label/" + section + "/" + key, out DispName);
        }
    }

    private static readonly Lazy<Dictionary<string, string>> settings =
        new Lazy<Dictionary<string, string>>(() => Load("config-50"));
    private static readonly List<ConfigurationManagerAttributes> configLabels = new List<ConfigurationManagerAttributes>();
    private static bool configEnglish;

    // The game initializes its locale after plugin binding. Update only the
    // presentation tags when that locale changes, leaving saved keys intact.
    internal static void RefreshSettings()
    {
        bool next = Active;
        if (next == configEnglish) return;
        configEnglish = next;
        foreach (var label in configLabels) label.Apply(next);
    }

    // Supply a short Chinese heading before the detailed help. Localized F12
    // tags may still override it without changing the stored section or key.
    private static string Tooltip(string key, string help)
    {
        string title = key switch
        {
            "EnableBridgeOverhaul" => "舰桥主界面总开关",
            "AdjutantCharacterId" => "舰桥值班人形",
            "EnableCameraBreathing" => "镜头呼吸效果",
            "ProjectionScale" => "投影缩放",
            "ProjectionOffsetX" => "投影水平偏移",
            "ProjectionOffsetY" => "投影垂直偏移",
            "Enabled" => "人形外观与语音总开关",
            "ShowWornGear" => "显示穿戴装备",
            "ShowRemoteAppearances" => "显示联机玩家外观",
            "TeammateVoiceVolume" => "队友语音音量",
            "ShowVoiceSubtitles" => "显示语音字幕",
            "TacticalVoiceAlertsEnemies" => "有声指令惊动敌人",
            "CommandWheelHoldSeconds" => "指令轮盘长按时间",
            "EnableFacialExpressions" => "动态表情总开关",
            "EnableLivingRaidFaces" => "战局动态表情",
            "EnablePersonalRaidFaces" => "人形专属表情",
            "EnableSpokenRaidFaces" => "说话表情",
            "EnableRaidLipSync" => "战局语音口型同步",
            "EnableMicroEyeGaze" => "眼神微动",
            "ExpressionIntensity" => "表情强度",
            "ExperimentalLoungeExpressions" => "休息室表情测试",
            "SyncEnemyHitboxes" => "敌方受击判定同步",
            "ShowTeammateHealthBars" => "显示队友血条",
            "ToggleTeammateHudKey" => "队友面板开关键",
            "HighlightDownedTeammates" => "倒地队友高亮",
            "TeammateHudVerticalAnchor" => "队友面板垂直位置",
            "EnableCommandVisualizer" => "战术指令可视化",
            "ShowLaserOnCommandWheel" => "轮盘指示激光",
            "PreAimLaserKey" => "预瞄激光按键",
            "PreAimLaserHoldMode" => "按住启用预瞄激光",
            "ShowBeaconThroughWalls" => "隔墙显示信标",
            "CommandVisualOpacity" => "指令标记不透明度",
            "PreviewMaxEdge" => "人物预览最大边长",
            "EnemyRenderLOD" => "敌方渲染细节分级",
            "EnemyClothPhysics" => "敌方服装物理",
            "EffectiveStatus" => "当前性能配置",
            "PerformanceTier" => "性能档位",
            "AdaptiveMemoryGuard" => "自适应内存保护",
            "CustomSchemaVersion" => "自定义配置版本",
            "LegacyMigrationVersion" => "旧配置迁移版本",
            "SelfTextureMaxEdge" => "本人贴图最大边长",
            "EscortTextureMaxEdge" => "队友贴图最大边长",
            "EnemyTextureMaxEdge" => "敌方贴图最大边长",
            "EnableEnemyAppearances" => "敌方人形外观",
            "SkipTherapistLegacyScene" => "跳过医生旧场景",
            "CustomStageMaxPixels" => "舞台最大像素数",
            "CustomStageMinScale" => "舞台最小渲染比例",
            "CustomStageMaxScale" => "舞台最大渲染比例",
            "CustomShadowDirMax" => "方向光阴影分辨率上限",
            "CustomShadowSpotSize" => "聚光灯阴影分辨率",
            "CustomShadowAllowNear2x" => "近景阴影双倍超采样",
            "CustomForceSingleFrameSun" => "单帧日光缓冲",
            "CustomEscortPhysFullDist" => "队友物理全帧率距离",
            "CustomEscortPhysHalfDist" => "队友物理半帧率距离",
            "CustomEnemyPhysBudget" => "敌方物理人数上限",
            "CustomBridgePhysicsMode" => "舰桥人形物理模式",
            "CustomSkinMeshPackMaxMiB" => "皮肤网格缓存上限",
            "CustomAudioCacheMaxMiB" => "语音缓存上限",
            "CustomLoungeRespectMip" => "宿舍贴图跟随游戏质量",
            "CustomLoungeMaxAniso" => "宿舍各向异性过滤上限",
            "CustomMirrorMaxPixels" => "镜面反射最大像素数",
            "CustomMirrorMsaa" => "镜面多重采样抗锯齿",
            "CustomFullResidentPreload" => "宿舍居民完整预加载",
            "CustomOutlineMaxDist" => "角色描边最大距离",
            "CustomBone2MaxDistEnemy" => "敌方双骨骼蒙皮最大距离",
            "TeammateTexture1024" => "队友贴图旧版设置",
            "Gfl2RaidLighting" => "战局人形光照总开关",
            "BattleLightingL1" => "战局基础光照",
            "SunHistoryL1" => "日照历史过滤",
            "LocalLightResponseL2" => "局部光源响应",
            "LowLightResponseL3" => "暗部光照响应",
            "DiffuseDefinition" => "漫反射明暗层次",
            "RaidBrightnessEv" => "战局人形曝光补偿",
            "UseOriginalD3D11" => "原版 D3D11 着色",
            "Selection" => "当前人形与衣装",
            _ => null
        };
        return title == null ? help : title + "\n" + help;
    }

    internal static ConfigEntry<T> BindLocalized<T>(this ConfigFile file, string section, string key, T value, string description) =>
        file.BindLocalized(section, key, value, new ConfigDescription(description));

    internal static ConfigEntry<T> BindLocalized<T>(this ConfigFile file, string section, string key, T value, ConfigDescription description)
    {
        if (file.TryGetEntry<T>(section, key, out var existing)) return existing;
        description ??= ConfigDescription.Empty;
        var label = new ConfigurationManagerAttributes { section = section, key = key };
        label.Apply(configEnglish);
        var original = description.Tags ?? Array.Empty<object>();
        var tags = new object[original.Length + 1];
        original.CopyTo(tags, 0);
        tags[original.Length] = label;
        var entry = file.Bind(section, key, value, new ConfigDescription(Tooltip(key, description.Description), description.AcceptableValues, tags));
        configLabels.Add(label);
        return entry;
    }
}
