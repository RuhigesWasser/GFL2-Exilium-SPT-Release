using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.ElmoAudio;

internal sealed class MusicPlayer : IDisposable
{
	private struct Mark
	{
		public int id;

		public int position;
	}

	internal const string Home = "bridge";

	internal const string Try = "preview";

	private readonly AudioPlugin plugin;

	private readonly NativeMix mix;

	private readonly GameObject host;

	private readonly Catalog library;

	private readonly Dictionary<string, Mark> marks = new Dictionary<string, Mark>();

	private RecordVoice live;

	private RecordVoice tail;

	private Packets cache;

	private Packets cache2;

	private LoadJob work;

	private float seconds = 0.35f;

	private float tailAt;

	private int finished;

	private double stoppedAt = -1.0;

	private double nextRecovery;

	private string lastContext = "";

	internal int SwapCount;

	internal int Wanted { get; private set; }

	internal int Current
	{
		get
		{
			if (live != null)
			{
				return live.Track.AudioId;
			}
			return 0;
		}
	}

	internal int Pending
	{
		get
		{
			if (Wanted == Current || Wanted == finished)
			{
				return 0;
			}
			return Wanted;
		}
	}

	internal double Elapsed
	{
		get
		{
			if (live != null)
			{
				return (double)live.Position(AudioSettings.dspTime) / (double)live.Track.Rate;
			}
			return 0.0;
		}
	}

	internal double Duration
	{
		get
		{
			if (live != null)
			{
				return (double)live.Track.Frames / (double)live.Track.Rate;
			}
			return 0.0;
		}
	}

	internal bool Running
	{
		get
		{
			if (live != null && (bool)live.Source)
			{
				return live.Source.isPlaying;
			}
			return false;
		}
	}

	internal MusicPlayer(AudioPlugin plugin, GameObject host, NativeMix mix)
	{
		this.plugin = plugin;
		this.host = host;
		this.mix = mix;
		library = plugin.Library;
	}

	private static bool SameSong(int a, int b)
	{
		if (a != b)
		{
			if (a == 30027 || a == 30028)
			{
				if (b != 30027)
				{
					return b == 30028;
				}
				return true;
			}
			return false;
		}
		return true;
	}

	private void Save(RecordVoice v)
	{
		if (v != null && !(v.Context != "bridge"))
		{
			marks[v.Context] = new Mark
			{
				id = v.Track.AudioId,
				position = v.Position(AudioSettings.dspTime)
			};
		}
	}

	internal void Forget(string context)
	{
		marks.Remove(context);
	}

	internal void FinishPreview(string area, int id)
	{
		if (live != null && live.Context == "preview" && Current == id)
		{
			live.Context = area;
		}
	}

	internal void Halt(bool keep, bool dropCache = false, bool holdMenu = false)
	{
		stoppedAt = -1.0;
		if (keep)
		{
			Save(live);
		}
		bool num = live != null || Wanted != 0;
		live?.Dispose();
		live = null;
		tail?.Dispose();
		tail = null;
		if (dropCache)
		{
			cache = (cache2 = null);
			work = null;
		}
		int num2 = (Wanted = 0);
		finished = num2;
		lastContext = "";
		if (holdMenu)
		{
			mix.Claim();
		}
		else
		{
			mix.Release();
		}
		if (num)
		{
			plugin.Changed();
		}
	}

	private void Defect(Asset a, string why)
	{
		a.Available = false;
		plugin.Warn("Record " + a.AudioId + " disabled: " + why);
		if (live != null && live.Track == a)
		{
			Halt(keep: false, dropCache: false, TarkovDisc.IsTrack(a.AudioId));
		}
		plugin.Failed(a.AudioId);
	}

	private Packets Read(int id)
	{
		if (work != null && work.Done)
		{
			LoadJob loadJob = work;
			work = null;
			if (loadJob.Packets == null)
			{
				Defect(loadJob.Item, loadJob.Error);
			}
			else
			{
				cache2 = cache;
				cache = loadJob.Packets;
			}
		}
		if (cache != null && cache.Item.AudioId == id)
		{
			return cache;
		}
		if (cache2 != null && cache2.Item.AudioId == id)
		{
			return cache2;
		}
		if (work == null && library.Available(id))
		{
			work = new LoadJob(library.Scores[id]);
		}
		return null;
	}

	private void Start(Asset song, Packets packet, string context)
	{
		bool flag = live != null && live.Context == context && SameSong(Current, song.AudioId);
		int position = 0;
		double num = AudioSettings.dspTime + 0.055;
		Mark value;
		if (flag)
		{
			position = live.Position(num);
		}
		else if (context == "bridge" && marks.TryGetValue(context, out value) && SameSong(value.id, song.AudioId))
		{
			position = value.position;
		}
		bool flag2 = context == "preview" || live?.Context == "preview";
		seconds = (flag ? 0.9f : (flag2 ? 0.19f : ((context == "result") ? 0.1f : ((live == null) ? 0.8f : 0.7f))));
		RecordVoice recordVoice = new RecordVoice(host, mix.Music, song, packet, context, position, num);
		if (!flag)
		{
			Save(live);
		}
		tail?.Dispose();
		tail = live;
		tailAt = tail?.Level ?? 0f;
		live = recordVoice;
		stoppedAt = -1.0;
		SwapCount++;
		mix.Claim();
		plugin.Changed();
	}

	private bool LostMenuStream(double now)
	{
		if (live == null || live.Context != "bridge" || !live.Track.Loop || !live.Started(now) || live.Source.isPlaying || AudioListener.pause || mix.MusicZero || !live.Source.isActiveAndEnabled || live.Source.timeSamples != 0)
		{
			stoppedAt = -1.0;
			return false;
		}
		if (stoppedAt < 0.0)
		{
			stoppedAt = now;
		}
		if (now - stoppedAt < 0.3 || now < nextRecovery)
		{
			return false;
		}
		nextRecovery = now + 3.0;
		return true;
	}

	internal void Tick(int id, string context)
	{
		if (id == 91000000)
		{
			if (live != null || tail != null || Wanted != 0)
			{
				Halt(keep: true, dropCache: false, holdMenu: true);
			}
			else
			{
				mix.Claim();
			}
			return;
		}
		if (!mix.Valid || id == 0 || !library.Available(id))
		{
			if (live != null || tail != null || Wanted != 0 || mix.Claimed)
			{
				Halt(keep: true);
			}
			return;
		}
		if (id != Wanted || context != lastContext)
		{
			Wanted = id;
			lastContext = context;
			finished = 0;
			plugin.Changed();
		}
		if (finished == id)
		{
			mix.Claim();
			return;
		}
		RecordVoice recordVoice = live;
		if (recordVoice != null)
		{
			RecordStream decoder = recordVoice.Decoder;
			if (((decoder != null) ? new bool?(decoder.Failed) : ((bool?)null)) == true)
			{
				Defect(live.Track, "audio packet");
				return;
			}
		}
		if (live != null && TarkovDisc.IsTrack(Current) && (bool)live.Source)
		{
			AudioClip clip = live.Source.clip;
			if (!clip || !library.Scores.TryGetValue(Current, out var value) || value.NativeClip != clip)
			{
				Halt(keep: true, dropCache: false, holdMenu: true);
				return;
			}
			if (clip.loadState == AudioDataLoadState.Failed)
			{
				Defect(value, "native clip");
				return;
			}
		}
		if (live != null && (!live.Source || live.Source.outputAudioMixerGroup != mix.Music || LostMenuStream(AudioSettings.dspTime)))
		{
			Halt(keep: true, dropCache: false, holdMenu: true);
			return;
		}
		if (live != null && id == Current && live.Context != context)
		{
			if (context == "preview" || live.Context == "preview")
			{
				Save(live);
				live.Context = context;
				plugin.Changed();
			}
			else
			{
				live.Context = context;
			}
		}
		if (live == null || id != Current || live.Context != context)
		{
			if (live == null)
			{
				mix.Claim();
			}
			bool num = TarkovDisc.IsTrack(id);
			Asset asset = library.Scores[id];
			Packets packets = (num ? null : Read(id));
			if (num || packets != null)
			{
				try
				{
					Start(asset, packets, context);
				}
				catch (Exception ex)
				{
					Defect(asset, ex.Message);
					return;
				}
			}
		}
		if (live == null)
		{
			return;
		}
		mix.Claim();
		double dspTime = AudioSettings.dspTime;
		float gain = plugin.Speech.Gain;
		float scale = plugin.MusicLoudnessScale.Value;
		if (!live.Started(dspTime))
		{
			tail?.Apply(tailAt, mix.MusicZero, gain, scale);
			return;
		}
		if (live.Track.Loop)
		{
			live.Position(dspTime);
		}
		if (live.Complete(dspTime))
		{
			finished = Current;
			live.Dispose();
			live = null;
			tail?.Dispose();
			tail = null;
			plugin.Changed();
			return;
		}
		float num2 = Mathf.Min(1f, live.Level + Math.Min(Time.unscaledDeltaTime, 0.08f) / seconds);
		live.Apply(num2, mix.MusicZero, gain, scale);
		if (tail != null)
		{
			tail.Apply(tailAt * (1f - num2), mix.MusicZero, gain, scale);
			if (num2 >= 1f || tail.Complete(dspTime))
			{
				tail.Dispose();
				tail = null;
			}
		}
	}

	public void Dispose()
	{
		Halt(keep: false, dropCache: true);
		marks.Clear();
	}
}
