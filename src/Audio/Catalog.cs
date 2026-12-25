using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Gfl2.ElmoAudio;

internal sealed class Catalog
{
	public int Format;

	public Asset[] Tracks;

	public Asset[] Sounds;

	public AlbumInfo[] Albums;

	public Song[] Records;

	internal Dictionary<int, Asset> Scores;

	internal Dictionary<int, Song> Selectable;

	internal static Catalog Open(string folder)
	{
		Catalog catalog = JsonConvert.DeserializeObject<Catalog>(File.ReadAllText(Path.Combine(folder, "Records.json")));
		if (catalog == null || catalog.Format != 1 || catalog.Records == null || catalog.Tracks == null || catalog.Sounds == null || catalog.Albums == null)
		{
			throw new InvalidDataException("Invalid record list");
		}
		catalog.Scores = catalog.Tracks.ToDictionary((Asset a) => a.AudioId);
		catalog.Selectable = catalog.Records.ToDictionary((Song a) => a.AudioId);
		foreach (Asset item in catalog.Tracks.Concat(catalog.Sounds))
		{
			if (item.Frames <= 0 || item.Frames > 57600000 || item.LoopStart < 0 || item.LoopStart >= item.Frames || !(item.Gain > 0f) || !(item.Gain <= 1f) || item.Bytes < 1 || item.Bytes > 64000000 || item.AudioId <= 0)
			{
				throw new InvalidDataException("Bad audio metadata");
			}
			bool flag = catalog.Scores.ContainsKey(item.AudioId);
			item.File = Path.Combine(folder, flag ? "Records" : "UI", item.AudioId + (flag ? ".eop" : ".pcm"));
			FileInfo fileInfo = new FileInfo(item.File);
			item.Available = fileInfo.Exists && fileInfo.Length == item.Bytes;
		}
		Song[] records = catalog.Records;
		foreach (Song r in records)
		{
			if (r.Bridge == null || !catalog.Scores.ContainsKey(r.AudioId) || !catalog.Albums.Any((AlbumInfo a) => a.CdId == r.CdId))
			{
				throw new InvalidDataException("Orphan audio " + r.AudioId);
			}
		}
		return catalog;
	}

	internal bool Available(int id)
	{
		if (id != 91000000)
		{
			if (Scores.TryGetValue(id, out var value) && value.Available)
			{
				if (TarkovDisc.IsTrack(id))
				{
					return value.NativeClip;
				}
				return true;
			}
			return false;
		}
		return true;
	}

	internal bool CanSelect(string scope, int id)
	{
		if (Available(id))
		{
			if (!Selectable.ContainsKey(id))
			{
				if (scope == "bridge")
				{
					if (id != 91000000)
					{
						return TarkovDisc.IsTrack(id);
					}
					return true;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal string Title(int id)
	{
		if (!Selectable.TryGetValue(id, out var value))
		{
			if (id != 91000000)
			{
				if (!TarkovDisc.IsTrack(id))
				{
					return id switch
					{
						30020 => "标题",
						30017 => "失败",
						30016 => "胜利",
						30014 => "出击准备",
						30028 => "远途",
						_ => "",
					};
				}
				return TarkovDisc.Label(id);
			}
			return "无";
		}
		return value.Title;
	}

	internal AlbumInfo[] AlbumsFor(string area)
	{
		return (from cd in Albums
			orderby cd.CdId
			select new AlbumInfo
			{
				CdId = cd.CdId,
				Title = cd.Title,
				CoverKey = cd.CoverKey,
				Tracks = (from x in Records.Where((Song r) => r.CdId == cd.CdId).Select(delegate(Song r)
					{
						Position bridge = r.Bridge;
						Asset asset = Scores[r.AudioId];
						return new RecordInfo
						{
							AudioId = r.AudioId,
							Title = r.Title,
							CdId = r.CdId,
							Album = cd.Title,
							CoverKey = cd.CoverKey,
							SourceId = bridge.SourceId,
							Slot = bridge.Slot,
							Order = bridge.Order,
							UnlockId = bridge.UnlockId,
							UnlockType = bridge.UnlockType,
							Available = asset.Available,
							Length = (double)asset.Frames / 48000.0,
							LoopStart = (double)asset.LoopStart / 48000.0
						};
					})
					orderby x.Slot
					select x).ToArray()
			}).ToArray();
	}
}
