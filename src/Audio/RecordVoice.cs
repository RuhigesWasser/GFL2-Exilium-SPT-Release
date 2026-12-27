using System;
using UnityEngine;
using UnityEngine.Audio;

namespace Gfl2.ElmoAudio;

internal sealed class RecordVoice : IDisposable
{
	internal readonly Asset Track;

	internal readonly AudioSource Source;

	internal readonly RecordStream Decoder;

	private readonly AudioClip clip;

	private readonly bool borrowed;

	private readonly int initial;

	private readonly double dspStart;

	internal float Level;

	internal string Context;

	private long laps;

	private int previous;

	private bool sampled;

	internal int Position(double now)
	{
		if (!Started(now))
		{
			return initial;
		}
		if ((bool)Source && Source.isPlaying)
		{
			int timeSamples = Source.timeSamples;
			if (Track.Loop && previous - timeSamples > Track.Frames / 2)
			{
				laps += Track.Frames;
			}
			previous = timeSamples;
			sampled = true;
			long num = (long)Math.Max(0.0, Math.Round((now - AudioSettings.dspTime) * (double)Track.Rate));
			return Track.Clamp(((!borrowed) ? initial : 0) + laps + timeSamples + num);
		}
		if (sampled && Track.Loop && Context == "bridge")
		{
			return Track.Clamp(((!borrowed) ? initial : 0) + laps + previous);
		}
		return Track.Clamp(initial + (long)Math.Max(0.0, Math.Round((now - dspStart) * (double)Track.Rate)));
	}

	internal bool Complete(double now)
	{
		if (!Track.Loop)
		{
			return Position(now) >= Track.Frames;
		}
		return false;
	}

	internal bool Started(double now)
	{
		return now >= dspStart;
	}

	internal RecordVoice(GameObject host, AudioMixerGroup group, Asset track, Packets data, string context, int position, double when)
	{
		if (!group)
		{
			throw new InvalidOperationException("Music group not ready");
		}
		Track = track;
		Context = context;
		initial = Track.Clamp(position);
		dspStart = when;
		borrowed = TarkovDisc.IsTrack(track.AudioId);
		try
		{
			if (borrowed)
			{
				clip = track.NativeClip;
				if (!clip || clip.loadState == AudioDataLoadState.Failed)
				{
					throw new InvalidOperationException("Native menu clip unavailable");
				}
			}
			else
			{
				Decoder = new RecordStream(data, initial);
				clip = AudioClip.Create("Elmo.Record." + Track.AudioId, Track.Frames, 2, 48000, stream: true, Decoder.Read);
				if (!clip)
				{
					throw new InvalidOperationException("Streaming clip creation failed");
				}
				clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
			}
			Source = AudioPlugin.MakeSource(host, group);
			Source.volume = 0f;
			Source.loop = Track.Loop;
			Source.clip = clip;
			if (borrowed && initial > 0)
			{
				Source.timeSamples = initial;
			}
			Source.PlayScheduled(when);
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	internal void Apply(float t, bool zero, float speech, float scale)
	{
		Level = Mathf.Clamp01(t);
		if ((bool)Source)
		{
			// Limit the source before fading so speech ducking still works at high gain.
			Source.volume = Mathf.Clamp01(Track.Gain * scale) * Mathf.Sin(Level * MathF.PI * 0.5f) * speech;
			Source.mute = zero;
		}
	}

	public void Dispose()
	{
		if ((bool)Source)
		{
			Source.Stop();
			Source.clip = null;
			UnityEngine.Object.Destroy(Source);
		}
		if (!borrowed && (bool)clip)
		{
			UnityEngine.Object.Destroy(clip);
		}
		Decoder?.Dispose();
	}
}
