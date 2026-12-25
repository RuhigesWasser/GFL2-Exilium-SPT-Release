using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.ElmoAudio;

internal sealed class SpeechFocus
{
	private const float Attack = 0.12f;

	private const float Hold = 0.24f;

	private const float Release = 0.6f;

	private const float Floor = 0.7079458f;

	private readonly List<AudioSource> voices = new List<AudioSource>(8);

	private float hold;

	private float amount;

	internal float Gain { get; private set; } = 1f;

	internal bool Watch(AudioSource source)
	{
		if (!source)
		{
			return false;
		}
		if (!voices.Contains(source))
		{
			voices.Add(source);
		}
		return true;
	}

	internal bool Forget(AudioSource source)
	{
		if ((object)source != null)
		{
			return voices.Remove(source);
		}
		return false;
	}

	internal void Tick(NativeMix mix, float delta, bool inMenu)
	{
		if (!inMenu)
		{
			Reset();
			return;
		}
		bool flag = false;
		for (int num = voices.Count - 1; num >= 0; num--)
		{
			AudioSource audioSource = voices[num];
			if (!audioSource)
			{
				voices.RemoveAt(num);
			}
			else if (!flag && audioSource.isActiveAndEnabled && audioSource.isPlaying && !audioSource.mute && !(audioSource.volume <= 0.0001f) && !audioSource.isVirtual && (audioSource.ignoreListenerPause || !AudioListener.pause) && !mix.SilentGroup(audioSource) && (!audioSource.clip || audioSource.timeSamples != 0))
			{
				flag = true;
			}
		}
		Advance(flag, delta);
	}

	internal void Advance(bool talking, float delta)
	{
		if (!(delta <= 0f))
		{
			if (talking)
			{
				hold = 0.24f;
				amount = Mathf.Min(1f, amount + delta / 0.12f);
			}
			else
			{
				float num = Mathf.Min(delta, hold);
				hold -= num;
				amount = Mathf.Max(0f, amount - (delta - num) / 0.6f);
			}
			float num2 = amount * amount * (3f - 2f * amount);
			Gain = 1f - 0.29205418f * num2;
		}
	}

	internal void Reset()
	{
		hold = (amount = 0f);
		Gain = 1f;
	}

	internal void Clear()
	{
		voices.Clear();
		Reset();
	}
}
