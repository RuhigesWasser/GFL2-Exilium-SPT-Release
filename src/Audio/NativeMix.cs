using System;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT.Settings;
using EFT.Settings.Sound;
using EFT.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Audio;

namespace Gfl2.ElmoAudio;

internal sealed class NativeMix : IDisposable
{
	private readonly GameObject host;

	private readonly Catalog db;

	private readonly AudioPlugin owner;

	private readonly FieldInfo musicField = AccessTools.Field(typeof(GUISounds), "audioSource_3");

	private GUISounds lastGui;

	private AudioSource native;

	private AudioSource claimed;

	private bool oldMute;

	private AudioMixer lastMaster;

	private readonly Dictionary<int, AudioClip> cues = new Dictionary<int, AudioClip>();

	private readonly Dictionary<int, float> gain = new Dictionary<int, float>();

	private readonly AudioSource[] fx = new AudioSource[4];

	private AudioSource hoverFx;

	private AudioSource cabin;

	private int next;

	private int lastFrame = -1;

	private int lastKey;

	private int lastHoverFrame = -1;

	private float lastTime;

	private float lastHoverTime;

	internal AudioMixerGroup Music;

	internal AudioMixerGroup UI;

	internal bool MusicZero = true;

	internal bool InterfaceZero = true;

	internal bool Results;

	private bool hideoutZero;

	internal int ClickCount;

	internal int LastClick;

	internal GUISounds Menu => lastGui;

	internal bool Valid
	{
		get
		{
			if ((bool)Music && (bool)native)
			{
				return Music == native.outputAudioMixerGroup;
			}
			return false;
		}
	}

	internal bool Claimed => claimed != null;

	internal bool MenuFading
	{
		get
		{
			if ((bool)native && native.isPlaying)
			{
				return native.volume > 0f;
			}
			return false;
		}
	}

	internal bool CabinOn
	{
		get
		{
			if ((bool)cabin)
			{
				return cabin.isPlaying;
			}
			return false;
		}
	}

	internal NativeMix(GameObject host, Catalog db, AudioPlugin owner)
	{
		this.host = host;
		this.db = db;
		this.owner = owner;
	}

	private void EnsureCues()
	{
		if (cues.Count != 0 || !UI)
		{
			return;
		}
		Asset[] sounds = db.Sounds;
		foreach (Asset asset in sounds)
		{
			try
			{
				if (!asset.Available || asset.Frames > 480000 || (asset.Channels != 1 && asset.Channels != 2) || asset.Bytes != asset.Frames * asset.Channels * 2)
				{
					throw new InvalidOperationException("Wave header " + asset.AudioId);
				}
				byte[] array = asset.Load();
				float[] array2 = new float[array.Length / 2];
				float num = ((asset.AudioId == 1020292) ? 4f : 1f);
				for (int j = 0; j < array2.Length; j++)
				{
					array2[j] = Mathf.Clamp((float)(short)(array[2 * j] | (array[2 * j + 1] << 8)) * (num / 32768f), -1f, 1f);
				}
				AudioClip audioClip = AudioClip.Create("Elmo.UI." + asset.AudioId, asset.Frames, asset.Channels, 48000, stream: false);
				if ((bool)audioClip)
				{
					audioClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
				}
				if (!audioClip || !audioClip.SetData(array2, 0))
				{
					if ((bool)audioClip)
					{
						UnityEngine.Object.Destroy(audioClip);
					}
					throw new Exception("Cannot create cue " + asset.AudioId);
				}
				cues.Add(asset.AudioId, audioClip);
				gain.Add(asset.AudioId, asset.Gain);
			}
			catch (Exception ex)
			{
				owner.Warn("Skipping UI " + asset.AudioId + " " + ex.Message);
			}
		}
	}

	internal bool Resolve()
	{
		GUISounds gUISounds = (Singleton<GUISounds>.Instantiated ? Singleton<GUISounds>.Instance : null);
		AudioMixer masterMixer = SoundSettingsController.MasterMixer;
		SoundSettingsGroup soundSettingsGroup = ((!Singleton<SettingsManager>.Instantiated) ? null : Singleton<SettingsManager>.Instance?.Sound?.Settings);
		MusicZero = soundSettingsGroup == null || soundSettingsGroup.OverallVolume.Value == 0 ||
			soundSettingsGroup.MusicVolume.Value == 0 || owner.MusicLoudnessScale.Value <= 0f;
		InterfaceZero = soundSettingsGroup == null || soundSettingsGroup.OverallVolume.Value == 0 || soundSettingsGroup.InterfaceVolume.Value == 0;
		hideoutZero = soundSettingsGroup == null || soundSettingsGroup.OverallVolume.Value == 0 || soundSettingsGroup.HideoutVolume.Value == 0;
		Results = soundSettingsGroup?.MusicOnRaidEnd.Value ?? false;
		bool result = false;
		if ((object)gUISounds != lastGui || masterMixer != lastMaster || !Valid || !UI)
		{
			AudioSource audioSource = native;
			AudioMixerGroup music = Music;
			AudioMixerGroup uI = UI;
			native = ((gUISounds == null) ? null : (musicField?.GetValue(gUISounds) as AudioSource));
			Music = (native ? native.outputAudioMixerGroup : null);
			if (!Music || Music.name != "Music" || Music.audioMixer != masterMixer)
			{
				Music = null;
			}
			UI = ((gUISounds == null) ? null : gUISounds.GetCommonSoundsMixerGroup());
			if (!UI || UI.name != "UI" || UI.audioMixer != masterMixer)
			{
				UI = null;
				if ((bool)masterMixer)
				{
					AudioMixerGroup[] array = masterMixer.FindMatchingGroups("UI");
					foreach (AudioMixerGroup audioMixerGroup in array)
					{
						if ((bool)audioMixerGroup && audioMixerGroup.name == "UI")
						{
							UI = audioMixerGroup;
							break;
						}
					}
				}
			}
			if (audioSource != native || music != Music)
			{
				if (claimed != native)
				{
					Release();
				}
				result = true;
			}
			if (uI != UI)
			{
				Silence();
				if ((bool)cabin)
				{
					cabin.outputAudioMixerGroup = UI;
				}
				AudioSource[] array2 = fx;
				foreach (AudioSource audioSource2 in array2)
				{
					if ((bool)audioSource2)
					{
						audioSource2.outputAudioMixerGroup = UI;
					}
				}
				if ((bool)hoverFx)
				{
					hoverFx.outputAudioMixerGroup = UI;
				}
			}
			lastGui = gUISounds;
			lastMaster = masterMixer;
		}
		bool flag = InterfaceZero || !UI;
		if ((bool)cabin && cabin.mute != flag)
		{
			cabin.mute = flag;
		}
		for (int j = 0; j < fx.Length; j++)
		{
			if ((bool)fx[j] && fx[j].mute != flag)
			{
				fx[j].mute = flag;
			}
		}
		if ((bool)hoverFx && hoverFx.mute != flag)
		{
			hoverFx.mute = flag;
		}
		return result;
	}

	internal bool SilentGroup(AudioSource src)
	{
		var group = src.outputAudioMixerGroup;
		return group && ((InterfaceZero && group == UI) ||
			(hideoutZero && group.audioMixer == lastMaster && group.name == "Hideout"));
	}

	internal void DeviceReset(bool keepClaim = false)
	{
		if (!keepClaim)
		{
			Release();
		}
		Silence();
		if ((bool)cabin)
		{
			UnityEngine.Object.Destroy(cabin);
		}
		cabin = null;
		for (int i = 0; i < fx.Length; i++)
		{
			if ((bool)fx[i])
			{
				UnityEngine.Object.Destroy(fx[i]);
			}
			fx[i] = null;
		}
		if ((bool)hoverFx)
		{
			UnityEngine.Object.Destroy(hoverFx);
		}
		hoverFx = null;
		foreach (AudioClip value in cues.Values)
		{
			if ((bool)value)
			{
				UnityEngine.Object.Destroy(value);
			}
		}
		gain.Clear();
		cues.Clear();
		lastGui = null;
		native = null;
		lastMaster = null;
		Music = (UI = null);
	}

	internal void Claim()
	{
		if (Valid)
		{
			HoldSource(native);
		}
	}

	internal void HoldSource(AudioSource source)
	{
		if ((bool)source)
		{
			if (claimed != source)
			{
				Release();
				claimed = source;
				oldMute = source.mute;
			}
			if (!claimed.mute)
			{
				claimed.mute = true;
			}
		}
	}

	internal void Release()
	{
		if ((bool)claimed && claimed.mute)
		{
			claimed.mute = oldMute;
		}
		claimed = null;
	}

	internal void Bed(bool on, bool dim = false, bool cut = false)
	{
		if (!on && (!cabin || !cabin.isPlaying))
		{
			return;
		}
		if (on && !cut)
		{
			EnsureCues();
		}
		AudioClip value = default(AudioClip);
		float scale = owner.CabinAmbienceScale.Value;
		if (!UI || !cues.TryGetValue(90022, out value) || cut || scale <= 0f)
		{
			if ((bool)cabin)
			{
				cabin.Stop();
				cabin.volume = 0f;
			}
			return;
		}
		if (!cabin)
		{
			cabin = AudioPlugin.MakeSource(host, UI);
			cabin.loop = true;
			cabin.volume = 0f;
			cabin.clip = value;
		}
		cabin.mute = InterfaceZero;
		if (on && !cabin.isPlaying)
		{
			cabin.Play();
		}
		float level = Mathf.Clamp01(gain[90022] * scale);
		float target = (on ? (level * (dim ? 0.5f : 1f) * Mathf.Sqrt(owner.Speech.Gain)) : 0f);
		float maxDelta = Mathf.Max(gain[90022], level) * Time.unscaledDeltaTime / (on ? 0.62f : 0.22f);
		cabin.volume = Mathf.MoveTowards(cabin.volume, target, maxDelta);
		if (!on && cabin.volume == 0f)
		{
			cabin.Stop();
		}
	}

	internal void Click(int id)
	{
		EnsureCues();
		if (!UI || !cues.TryGetValue(id, out var value) || !value)
		{
			return;
		}
		int frameCount = Time.frameCount;
		float unscaledTime = Time.unscaledTime;
		if (lastFrame != frameCount && (id != lastKey || !(unscaledTime - lastTime < id switch
		{
			1020004 => 0.6f,
			1020282 => 0.12f,
			_ => 0.055f,
		})))
		{
			lastKey = id;
			lastTime = unscaledTime;
			lastFrame = frameCount;
			int num = ((id == 1020282) ? 3 : (next++ % 3));
			AudioSource audioSource = fx[num];
			if (!audioSource)
			{
				audioSource = (fx[num] = AudioPlugin.MakeSource(host, UI));
			}
			audioSource.Stop();
			audioSource.mute = InterfaceZero;
			audioSource.clip = value;
			audioSource.volume = gain[id];
			audioSource.loop = false;
			audioSource.Play();
			LastClick = id;
			ClickCount++;
		}
	}

	internal void Hover()
	{
		if (owner?.HoverSoundEnabled != null && !owner.HoverSoundEnabled.Value)
		{
			return;
		}
		EnsureCues();
		if (!UI || InterfaceZero || !cues.TryGetValue(1020292, out var value) || !value)
		{
			return;
		}
		int frameCount = Time.frameCount;
		float unscaledTime = Time.unscaledTime;
		if (lastHoverFrame != frameCount && !(unscaledTime - lastHoverTime < 0.055f))
		{
			lastHoverFrame = frameCount;
			lastHoverTime = unscaledTime;
			if (!hoverFx)
			{
				hoverFx = AudioPlugin.MakeSource(host, UI);
			}
			hoverFx.Stop();
			hoverFx.mute = InterfaceZero;
			hoverFx.clip = value;
			hoverFx.volume = gain[1020292];
			hoverFx.loop = false;
			hoverFx.Play();
		}
	}

	internal void Silence()
	{
		if ((bool)cabin)
		{
			cabin.Stop();
			cabin.volume = 0f;
		}
		AudioSource[] array = fx;
		foreach (AudioSource audioSource in array)
		{
			if ((bool)audioSource)
			{
				audioSource.Stop();
			}
		}
		if ((bool)hoverFx)
		{
			hoverFx.Stop();
		}
	}

	public void Dispose()
	{
		DeviceReset();
	}
}
