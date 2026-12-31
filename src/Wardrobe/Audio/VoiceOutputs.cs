using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT.Settings;
using EFT.Settings.Sound;
using UnityEngine;
using UnityEngine.Audio;

namespace Gfl2.Destroyer
{
    internal sealed partial class CharacterAudio
    {
        // Only the private 2D sources created by the wardrobe belong here.
        // EFT owns all nonzero slider curves. Never overwrite somebody else's mute.
        private enum VoiceBus { UI, PlayerSpeech, Earpiece }
        private static readonly string[] VoiceGroupNames =
        {
            "UI", "ClientPlayerSpeech",
            "Bypass" // Master/InGame/World/Bypass. SFXBypass is a different group.
        };

        private struct VoiceOutput
        {
            public AudioSource Source;
            public VoiceBus Bus;
            public float Gain;
        }

        private static readonly int[] EftVolumeDbSteps = { -80, -40, -30, -25, -20, -17, -11, -8, -5, -2, 0 };
        private readonly List<VoiceOutput> voiceOutputs = new List<VoiceOutput>(8);
        private readonly AudioMixerGroup[] voiceGroups = new AudioMixerGroup[VoiceGroupNames.Length];
        private readonly float[] voiceGroupRetry = new float[VoiceGroupNames.Length];
        private AudioMixer voiceMaster;
        private volatile bool resetVoiceMixer;
        private bool voiceDeviceSubscribed;
        private float teammateVoiceScale = 1f;
        private float eftChatVolumeScale = 1f;
        private int lastEftChatVolume = -1;

        internal float TeammateVoiceScale => teammateVoiceScale;
        internal float EffectiveTeammateVoiceScale
        {
            get
            {
                RefreshEftChatVolume(false);
                return teammateVoiceScale * eftChatVolumeScale;
            }
        }
        partial void OnTeammateVoiceScaleChanged();

        private static float ConvertEftVolumeStepToLinear(int step)
        {
            if (step <= 0) return 0f;
            if (step >= EftVolumeDbSteps.Length - 1) return 1f;
            int db = EftVolumeDbSteps[step];
            return db <= -79 ? 0f : Mathf.Pow(10f, db / 20f);
        }

        private bool RefreshEftChatVolume(bool notifyOnChange)
        {
            try
            {
                var settings = Singleton<SettingsManager>.Instantiated ? Singleton<SettingsManager>.Instance?.Sound?.Settings : null;
                if (settings == null || settings.ChatVolume == null) return false;
                int step = settings.ChatVolume.Value;
                if (step < 0) step = 0;
                else if (step >= EftVolumeDbSteps.Length) step = EftVolumeDbSteps.Length - 1;
                if (step == lastEftChatVolume) return false;
                lastEftChatVolume = step;
                eftChatVolumeScale = ConvertEftVolumeStepToLinear(step);
                if (notifyOnChange)
                {
                    if (voiceOutputs.Count != 0) SyncVoiceOutputs(null);
                    OnTeammateVoiceScaleChanged();
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal void SetTeammateVoiceScale(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) value = 1f;
            float clamped = Mathf.Clamp(value, 0f, 1.5f);
            if (Math.Abs(teammateVoiceScale - clamped) <= 0.0001f) return;
            teammateVoiceScale = clamped;
            RefreshEftChatVolume(false);
            if (voiceOutputs.Count != 0) SyncVoiceOutputs(null);
            OnTeammateVoiceScaleChanged();
        }

        private void OnVoiceDeviceChanged(bool deviceChanged) => resetVoiceMixer = true;

        private AudioMixerGroup ResolveVoiceGroup(VoiceBus bus)
        {
            if (!voiceMaster) return null;
            int i = (int)bus;
            if (voiceGroups[i]) return voiceGroups[i];
            float now = Time.unscaledTime;
            if (now < voiceGroupRetry[i]) return null;
            voiceGroupRetry[i] = now + .1f;
            var name = VoiceGroupNames[i];
            var matches = voiceMaster.FindMatchingGroups(name);
            if (matches != null)
                foreach (var group in matches)
                    if (group && group.audioMixer == voiceMaster && group.name == name)
                        return voiceGroups[i] = group;
            return null;
        }

        internal void BindAuditionOutput(AudioSource source) => BindVoiceOutput(source, VoiceBus.UI, .92f);

        private void BindVoiceOutput(AudioSource source, VoiceBus bus, float gain)
        {
            // Run synchronously before Play(), even if the music plugin is disabled.
            // Keep clip/subtitle timing intact while waiting for EFT to restore its mixer.
            source.volume = 0f;
            if (!voiceDeviceSubscribed)
            {
                AudioSettings.OnAudioConfigurationChanged += OnVoiceDeviceChanged;
                voiceDeviceSubscribed = true;
            }
            for (int i = voiceOutputs.Count - 1; i >= 0; --i)
                if (voiceOutputs[i].Source == source) voiceOutputs.RemoveAt(i);
            voiceOutputs.Add(new VoiceOutput { Source = source, Bus = bus, Gain = gain });
            SyncVoiceOutputs(source);
        }

        internal void TickVoiceOutputs()
        {
            bool chatChanged = RefreshEftChatVolume(true);
            if (!chatChanged && voiceOutputs.Count != 0) SyncVoiceOutputs(null);
        }

        private void SyncVoiceOutputs(AudioSource starting)
        {
            try
            {
                var master = SoundSettingsController.MasterMixer;
                if (resetVoiceMixer || master != voiceMaster)
                {
                    resetVoiceMixer = false;
                    voiceMaster = master;
                    Array.Clear(voiceGroups, 0, voiceGroups.Length);
                    Array.Clear(voiceGroupRetry, 0, voiceGroupRetry.Length);
                }
                var settings = Singleton<SettingsManager>.Instantiated ? Singleton<SettingsManager>.Instance?.Sound?.Settings : null;
                RefreshEftChatVolume(false);
                float effectiveTeammateScale = teammateVoiceScale * eftChatVolumeScale;
                bool silent = !master || settings == null || settings.OverallVolume.Value <= 0;
                bool uiSilent = silent || settings.InterfaceVolume.Value <= 0;
                bool earpieceSilent = silent || effectiveTeammateScale <= 0.001f;
                bool paused = Gfl2Bool.AudioListenerPause();
                for (int i = voiceOutputs.Count - 1; i >= 0; --i)
                {
                    var output = voiceOutputs[i];
                    var source = output.Source;
                    if (!source || (source != starting && !source.isPlaying && !paused))
                    {
                        voiceOutputs.RemoveAt(i);
                        continue;
                    }

                    try
                    {
                        var group = ResolveVoiceGroup(output.Bus);
                        if (group && source.outputAudioMixerGroup != group) source.outputAudioMixerGroup = group;
                        bool busSilent = output.Bus == VoiceBus.UI
                            ? uiSilent
                            : (output.Bus == VoiceBus.Earpiece ? earpieceSilent : silent);
                        bool held = !group || source.outputAudioMixerGroup != group || busSilent;
                        float scaledGain = output.Gain;
                        if (output.Bus == VoiceBus.PlayerSpeech)
                            scaledGain *= eftChatVolumeScale;
                        else if (output.Bus == VoiceBus.Earpiece)
                            scaledGain = Mathf.Clamp01(scaledGain * effectiveTeammateScale);
                        float gain = held ? 0f : scaledGain;
                        if (source.volume != gain) source.volume = gain;
                    }
                    catch (Exception ex)
                    {
                        if (source) source.volume = 0f;
                        Failure("voice routing " + output.Bus, ex);
                    }
                }
            }
            catch (Exception ex)
            {
                foreach (var output in voiceOutputs)
                    if (output.Source) output.Source.volume = 0f;
                Failure("voice mixer", ex);
            }
        }

        private void DisposeVoiceOutputs()
        {
            if (voiceDeviceSubscribed) AudioSettings.OnAudioConfigurationChanged -= OnVoiceDeviceChanged;
            voiceDeviceSubscribed = false;
            voiceOutputs.Clear();
            voiceMaster = null;
            lastEftChatVolume = -1;
            eftChatVolumeScale = 1f;
            Array.Clear(voiceGroups, 0, voiceGroups.Length);
        }
    }
}
