using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.NextObservedPlayer;
using EFT.Settings;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed partial class CharacterAudio
{
    private ConfigEntry<float> selfStepGain, teamStepGain, teamVoiceGain;
    private static readonly int[] ChatDb = { -80, -40, -30, -25, -20, -17, -11, -8, -5, -2, 0 };

    private void BindDemoMixer()
    {
        ConfigEntry<float> Gain(string key, string tooltip) => owner.Config.Bind("Audio", key, 1f,
            new ConfigDescription(tooltip, new AcceptableValueRange<float>(0f, 1.5f)));
        selfStepGain = Gain("SelfFootstepVolume",
            "自身脚步音量（下一步生效）\n仅调节自己第一人称听到的脚步。0 静音，1 原始音量，1.5 放大。独立于聊天音量，不影响队友、敌人或 AI 听觉。"
            + "\nOwn first-person footsteps only. 0 mutes, 1 restores normal volume, 1.5 boosts. AI hearing stays unchanged.");
        teamStepGain = Gain("TeammateFootstepVolume",
            "队友脚步音量（下一步生效）\n仅调节自己听到的护航和同组联机队友脚步。0 静音，1 原始音量，1.5 放大。独立于聊天音量，不影响自身、敌人或 AI 听觉。"
            + "\nEscort and co-op squad footsteps only. 0 mutes, 1 restores normal volume, 1.5 boosts. AI hearing stays unchanged.");
        teamVoiceGain = Gain("TeammateVoiceVolume",
            "队友语音音量\n护航和同组队友的语音倍率。0 静音，1 原始音量，1.5 放大。游戏的聊天音量同时控制自己和队友的语音，包括呼吸、受伤和死亡。听不到语音时请先调高聊天音量。此项不影响敌方语音、枪声、脚步或 AI 听觉。"
            + "\nFriendly speech multiplier. 0 mutes, 1 restores normal volume, 1.5 boosts. Raise Chat volume to hear your own and friendly voices, including breathing, injury and death.");
    }

    private static float DemoFootstepVolume(Player actor)
    {
        var mixer = active;
        if (mixer == null || actor == null) return 1f;
        if (actor.IsYourPlayer) return mixer.selfStepGain?.Value ?? 1f;
        return mixer.owner.IsFriendlyActor(actor.ProfileId, actor.PlayerBody?.Equipment?.Id.ToString(), actor)
            ? mixer.teamStepGain?.Value ?? 1f : 1f;
    }

    private static float DemoFootstepVolume(ObservedPlayerView actor)
    {
        var mixer = active;
        return mixer != null && actor != null &&
            mixer.owner.IsFriendlyActor(actor.ProfileId, actor.PlayerBody?.Equipment?.Id.ToString(), null)
            ? mixer.teamStepGain?.Value ?? 1f : 1f;
    }

    // Read the EFT level at playback, leaving the AI sound event and enemy clips intact.
    private float RaidVoiceVolume(bool local, bool friendly)
    {
        if (!local && !friendly) return 1f;
        float user = local ? 1f : teamVoiceGain?.Value ?? 1f;
        var sound = Singleton<SettingsManager>.Instantiated ? Singleton<SettingsManager>.Instance?.Sound?.Settings : null;
        if (sound?.ChatVolume == null) return user;
        int level = Mathf.Clamp(sound.ChatVolume.Value, 0, 10);
        return level == 0 ? 0f : user * Mathf.Pow(10f, ChatDb[level] / 20f);
    }
}
