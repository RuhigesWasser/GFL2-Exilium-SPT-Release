using System;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.ElmoAudio;

public static class ElmoMusicApi
{
	public const int Version = 1;

	public const string Bridge = "bridge";

	internal static AudioPlugin Owner;

	public static bool Ready
	{
		get
		{
			if (Owner != null && Owner.Ready)
			{
				return Owner.OnMainThread;
			}
			return false;
		}
	}

	public static event Action<string> Changed;

	public static AlbumInfo[] GetAlbums(string area)
	{
		if (!Ready || !Valid(area))
		{
			return Array.Empty<AlbumInfo>();
		}
		AlbumInfo[] array = Owner.Library.AlbumsFor(area);
		if (!(area == "bridge"))
		{
			return array;
		}
		return Owner.Tarkov.WithMenuDisc(array);
	}

	public static string GetCatalogJson(string area)
	{
		return JsonConvert.SerializeObject(GetAlbums(area));
	}

	public static PlaybackState GetState(string area)
	{
		if (!Ready || !Valid(area))
		{
			return null;
		}
		return Owner.Snapshot(area);
	}

	public static string GetStateJson(string area)
	{
		return JsonConvert.SerializeObject(GetState(area));
	}

	public static bool SelectTrack(string area, int audioId)
	{
		if (Ready && Valid(area))
		{
			return Owner.Select(area, audioId);
		}
		return false;
	}

	public static bool PreviewTrack(string area, int audioId)
	{
		if (Ready && Valid(area))
		{
			return Owner.Preview(area, audioId);
		}
		return false;
	}

	public static bool CancelPreview(string area)
	{
		if (Ready && Valid(area))
		{
			return Owner.Cancel(area);
		}
		return false;
	}

	public static bool CommitPreview(string area)
	{
		if (Ready && Valid(area))
		{
			return Owner.Commit(area);
		}
		return false;
	}

	public static bool ResetTrack(string area)
	{
		return SelectTrack(area, 30027);
	}

	public static bool RegisterSpeechSource(AudioSource source)
	{
		if (Ready)
		{
			return Owner.Speech.Watch(source);
		}
		return false;
	}

	public static bool UnregisterSpeechSource(AudioSource source)
	{
		if (Ready)
		{
			return Owner.Speech.Forget(source);
		}
		return false;
	}

	internal static bool Valid(string area)
	{
		return area == "bridge";
	}

	internal static void Notify(string area)
	{
		Action<string> changed = ElmoMusicApi.Changed;
		if (changed == null)
		{
			return;
		}
		Delegate[] invocationList = changed.GetInvocationList();
		for (int i = 0; i < invocationList.Length; i++)
		{
			Action<string> action = (Action<string>)invocationList[i];
			try
			{
				action(area);
			}
			catch (Exception ex)
			{
				Owner?.Warn("Music view: " + ex.Message);
			}
		}
	}

	internal static void Detach()
	{
		Owner = null;
		ElmoMusicApi.Changed = null;
	}
}
