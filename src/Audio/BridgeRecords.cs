using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEngine;

namespace Gfl2.ElmoAudio;

internal static class BridgeRecords
{
	internal sealed class Album
	{
		public int CdId;

		public string Title;

		public string CoverKey;

		public Track[] Tracks;
	}

	internal sealed class Track
	{
		public string Title;

		public int Slot;

		public int AudioId;

		public int Order;

		public bool Available;
	}

	internal sealed class State
	{
		public int SelectedId;

		public int PlayingId;

		public int PendingId;

		public string SelectedTitle;

		public bool Active;

		public bool Muted;

		public bool Playing;
	}

	private const BindingFlags Public = BindingFlags.Static | BindingFlags.Public;

	private static Type api;

	private static AssetBundle bank;

	internal static bool Available
	{
		get
		{
			if (api == null)
			{
				api = Type.GetType("Gfl2.ElmoAudio.ElmoMusicApi, Gfl2ElmoAudio", throwOnError: false);
				api?.GetEvent("Changed", BindingFlags.Static | BindingFlags.Public)?.AddEventHandler(null, new Action<string>(OnChanged));
			}
			object obj = api?.GetProperty("Ready", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
			bool flag = default(bool);
			int num;
			if (obj is bool)
			{
				flag = (bool)obj;
				num = 1;
			}
			else
			{
				num = 0;
			}
			return (byte)((uint)num & (flag ? 1u : 0u)) != 0;
		}
	}

	internal static event Action<string> Changed;

	private static void OnChanged(string area)
	{
		BridgeRecords.Changed?.Invoke(area);
	}

	private static object Call(string method, params object[] args)
	{
		return api?.GetMethod(method, BindingFlags.Static | BindingFlags.Public)?.Invoke(null, args);
	}

	internal static Album[] Library(string area)
	{
		if (!Available)
		{
			return Array.Empty<Album>();
		}
		return (from x in JsonConvert.DeserializeObject<Album[]>((string)Call("GetCatalogJson", area)).Where(delegate(Album x)
			{
				Track[] tracks = x.Tracks;
				return tracks != null && tracks.Length != 0;
			})
			orderby x.Tracks.Min((Track q) => q.Order), x.CdId
			select x).ToArray();
	}

	internal static State Read(string area)
	{
		if (!Available)
		{
			return null;
		}
		return JsonConvert.DeserializeObject<State>(((string)Call("GetStateJson", area)) ?? "null");
	}

	internal static bool Select(string area, int id)
	{
		bool flag = default(bool);
		int num;
		if (Available)
		{
			object obj = Call("SelectTrack", area, id);
			if (obj is bool)
			{
				flag = (bool)obj;
				num = 1;
			}
			else
			{
				num = 0;
			}
		}
		else
		{
			num = 0;
		}
		return (byte)((uint)num & (flag ? 1u : 0u)) != 0;
	}

	internal static void Cancel(string area)
	{
		if (Available)
		{
			Call("CancelPreview", area);
		}
	}

	internal static T Get<T>(string address) where T : UnityEngine.Object
	{
		if (!bank)
		{
			bank = AssetBundle.LoadFromFile(Path.Combine(Path.GetDirectoryName(typeof(AudioPlugin).Assembly.Location), "bridge-records.bundle"));
		}
		T obj = (bank ? bank.LoadAsset<T>(address) : null);
		if (!obj)
		{
			throw new InvalidDataException("Missing native music resource " + address);
		}
		return obj;
	}

	internal static RectTransform Spawn(string name, Transform parent)
	{
		GameObject gameObject = Get<GameObject>("assets/visual/" + name + ".prefab");
		RectTransform obj = (RectTransform)UnityEngine.Object.Instantiate(gameObject, parent, worldPositionStays: false).transform;
		obj.name = gameObject.name;
		obj.gameObject.SetActive(value: true);
		return obj;
	}

	internal static Sprite Art(string key)
	{
		return Get<Sprite>("assets/disc/" + key.ToLowerInvariant() + ".sprite");
	}

	internal static void Unload()
	{
		api?.GetEvent("Changed", BindingFlags.Static | BindingFlags.Public)?.RemoveEventHandler(null, new Action<string>(OnChanged));
		api = null;
		BridgeRecords.Changed = null;
		if ((bool)bank)
		{
			bank.Unload(unloadAllLoadedObjects: true);
		}
		bank = null;
	}
}
