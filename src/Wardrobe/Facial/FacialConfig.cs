using BepInEx.Configuration;
using UnityEngine;

namespace Gfl2.Destroyer
{
    /// <summary>
    /// BepInEx F12 Configuration entries for the Facial Expression, 20Hz Lip-Sync, Micro Eye-Gaze,
    /// Isolated Lounge Experiment, and Live Debug Audition panel.
    /// </summary>
    internal static class FacialConfig
    {
        private static ConfigEntry<bool> enableMaster;
        private static ConfigEntry<bool> raidPerformance;
        private static ConfigEntry<bool> personalRaidFaces;
        private static ConfigEntry<bool> spokenRaidFaces;
        private static ConfigEntry<bool> enableLipSync;
        private static ConfigEntry<bool> enableEyeGaze;
        private static ConfigEntry<float> intensityScale;
        private static ConfigEntry<bool> experimentalLounge;


        internal static bool Enabled => enableMaster == null || enableMaster.Value;
        internal static bool RaidPerformance => Enabled && (raidPerformance == null || raidPerformance.Value);
        internal static bool PersonalRaidFaces => RaidPerformance && (personalRaidFaces == null || personalRaidFaces.Value);
        internal static bool SpokenRaidFaces => PersonalRaidFaces && (spokenRaidFaces == null || spokenRaidFaces.Value);
        internal static bool LipSyncEnabled => Enabled && (enableLipSync == null || enableLipSync.Value);
        internal static bool EyeGazeEnabled => Enabled && (enableEyeGaze == null || enableEyeGaze.Value);
        internal static float Intensity => intensityScale != null ? Mathf.Clamp(intensityScale.Value, 0.25f, 1.35f) : 1.0f;
        internal static bool ExperimentalLoungeEnabled => Enabled && (experimentalLounge == null || experimentalLounge.Value);

        internal static bool AuditionEnabled => false;
        internal static FacialAuditionTarget AuditionTarget => FacialAuditionTarget.PortraitOrSelf;
        internal static FacialMood AuditionMood => FacialMood.Neutral;
        internal static bool AuditionSimulateLipSync => false;
        internal static bool AuditionLookAtCamera => false;

        internal static void Bind(ConfigFile config)
        {
            if (config == null) return;

            enableMaster = config.BindLocalized(
                "Facial",
                "EnableFacialExpressions",
                true,
                "总开关：启用战局与预览的动态面部表情系统（涵盖友军护航、自机第三人称/联机、心智幻化敌军）。");

            raidPerformance = config.BindLocalized(
                "Facial", "EnableLivingRaidFaces", true,
                "战局内使用角色自己的少前 2 表情动画，随注意力、动作和说话节奏变化。关闭可切回旧版战局表情。预览和试演沿用原逻辑。");

            personalRaidFaces = config.BindLocalized(
                "Facial", "EnablePersonalRaidFaces", true,
                "战局内启用人形本人的表情演出、特殊眼部状态和救援反应。关闭后保留原有普通战局表情及语音口型。");

            spokenRaidFaces = config.BindLocalized(
                "Facial", "EnableSpokenRaidFaces", true,
                "按战局中人形实际说的那句台词、重音和气口切换本人的表情。关闭后保留个人战局表情、特殊眼部状态、救援反应和语音口型。");

            enableLipSync = config.BindLocalized(
                "Facial",
                "EnableRaidLipSync",
                true,
                "启用 20Hz PCM 情感分层实时口型同步（说话时随音量与情绪张嘴，不受距离衰减影响）。");

            enableEyeGaze = config.BindLocalized(
                "Facial",
                "EnableMicroEyeGaze",
                true,
                "战局里根据注视对象、警戒和装填改变视线。瞄准与交火时保持前视。关闭后眼球回到原位。");

            intensityScale = config.BindLocalized(
                "Facial",
                "ExpressionIntensity",
                1.0f,
                new ConfigDescription(
                    "战局表情强度。默认 1.00，范围 0.25–1.35。眨眼闭合量受模型自身安全范围限制。",
                    new AcceptableValueRange<float>(0.25f, 1.35f)));

            experimentalLounge = config.BindLocalized(
                "Facial",
                "ExperimentalLoungeExpressions",
                true,
                "【实验性 · 随时可关】在整备室/休息室预览中启用语音试听/赠礼联动表情与口型（若观感违和，关闭此项立即恢复原厂静默待机）。");

        }
    }
}
