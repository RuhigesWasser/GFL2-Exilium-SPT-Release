using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace Gfl2.ElmoAudio;

internal sealed class TarkovDisc : IDisposable
{
	internal const int Off = 91000000;

	internal const int Cd = 9100;

	internal const string Key = "Img_MusicAlbum_Tarkov";

	private const string AlbumName = "塔科夫原声";

	private static readonly float[] Gains = new float[11]
	{
		0.199526f, 0.154882f, 0.130317f, 0.113501f, 0.103514f, 0.144544f, 0.1f, 0.134896f, 0.160325f, 0.124451f,
		0.142889f
	};

	private readonly FieldInfo field = AccessTools.Field(typeof(GUISounds), "_mainMenuMusic");

	private readonly AudioPlugin owner;

	private GUISounds menu;

	private AudioClip[] bound;

	private Texture2D texture;

	private Sprite sprite;

	private float retry;

	private bool warned;

	internal bool Frontend;

	internal bool SelectedOff
	{
		get
		{
			if (owner.Active)
			{
				return owner.Pick("bridge") == 91000000;
			}
			return false;
		}
	}

	internal TarkovDisc(AudioPlugin plugin)
	{
		owner = plugin;
	}

	internal static bool IsTrack(int id)
	{
		if (id > 91000000)
		{
			return id <= 91000000 + Gains.Length;
		}
		return false;
	}

	internal static string Label(int id)
	{
		return "Track " + (id - 91000000).ToString("D2", CultureInfo.InvariantCulture);
	}

	internal void Invalidate()
	{
		if (bound != null)
		{
			for (int i = 1; i <= Gains.Length; i++)
			{
				owner.Library.Scores.Remove(91000000 + i);
			}
			owner.Changed();
		}
		menu = null;
		bound = null;
		retry = 0f;
	}

	internal void Sync(GUISounds gui)
	{
		if ((object)menu != gui || !gui)
		{
			Invalidate();
		}
		if (!gui || field == null || ((object)menu == gui && Time.unscaledTime < retry))
		{
			return;
		}
		menu = gui;
		retry = Time.unscaledTime + ((bound == null) ? 0.1f : 1f);
		try
		{
			if (!(field.GetValue(gui) is AudioClip[] array) || array.Length == 0)
			{
				if (bound != null)
				{
					Invalidate();
				}
			}
			else
			{
				if (bound == array)
				{
					return;
				}
				Dictionary<int, Asset> dictionary = new Dictionary<int, Asset>();
				AudioClip[] array2 = array;
				foreach (AudioClip audioClip in array2)
				{
					if (!audioClip || audioClip.samples <= 0 || audioClip.frequency <= 0 || audioClip.loadState == AudioDataLoadState.Failed)
					{
						continue;
					}
					string name = audioClip.name;
					if (!string.IsNullOrEmpty(name) && name.StartsWith("track", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out var result) && result >= 1 && result <= Gains.Length)
					{
						int num = 91000000 + result;
						if (!dictionary.ContainsKey(num))
						{
							dictionary.Add(num, new Asset
							{
								AudioId = num,
								Name = name,
								Rate = audioClip.frequency,
								Channels = audioClip.channels,
								Frames = audioClip.samples,
								Loop = true,
								LoopStart = 0,
								Gain = Gains[result - 1],
								NativeClip = audioClip,
								Available = true
							});
						}
					}
				}
				for (int j = 1; j <= Gains.Length; j++)
				{
					owner.Library.Scores.Remove(91000000 + j);
				}
				foreach (KeyValuePair<int, Asset> item in dictionary)
				{
					owner.Library.Scores.Add(item.Key, item.Value);
				}
				bound = array;
				owner.LoggerNote("Tarkov disc: " + dictionary.Count + " native menu tracks + off, bridge only.");
				owner.Changed();
			}
		}
		catch (Exception ex)
		{
			if (!warned)
			{
				warned = true;
				owner.Warn("Menu record lookup: " + ex.Message);
			}
		}
	}

	internal AlbumInfo[] WithMenuDisc(AlbumInfo[] existing)
	{
		if (!Frontend || existing.Length == 0 || !Art())
		{
			return existing;
		}
		if (bound == null && (bool)owner.Mix.Menu)
		{
			retry = 0f;
			Sync(owner.Mix.Menu);
		}
		List<RecordInfo> list = new List<RecordInfo>(Gains.Length + 1);
		for (int i = 1; i <= Gains.Length; i++)
		{
			int num = 91000000 + i;
			if (owner.Library.Available(num))
			{
				Asset asset = owner.Library.Scores[num];
				int num2 = (int)Math.Round((double)asset.Frames / (double)asset.Rate);
				string title = Label(num) + "   ·   " + (num2 / 60).ToString("D2", CultureInfo.InvariantCulture) + ":" + (num2 % 60).ToString("D2", CultureInfo.InvariantCulture);
				list.Add(new RecordInfo
				{
					AudioId = num,
					CdId = 9100,
					Album = "塔科夫原声",
					CoverKey = "Img_MusicAlbum_Tarkov",
					Title = title,
					SourceId = i,
					Slot = i,
					Order = 2 + list.Count,
					Available = true,
					Length = (double)asset.Frames / (double)asset.Rate
				});
			}
		}
		list.Add(new RecordInfo
		{
			AudioId = 91000000,
			CdId = 9100,
			Album = "塔科夫原声",
			CoverKey = "Img_MusicAlbum_Tarkov",
			Title = "无",
			Slot = ((list.Count == 0) ? 1 : (Gains.Length + 1)),
			Order = 2 + list.Count,
			Available = true
		});
		List<AlbumInfo> list2 = new List<AlbumInfo>(existing);
		list2.Insert(1, new AlbumInfo
		{
			CdId = 9100,
			Title = "塔科夫原声",
			CoverKey = "Img_MusicAlbum_Tarkov",
			Tracks = list.ToArray()
		});
		return list2.ToArray();
	}

	internal Sprite Art()
	{
		if ((bool)sprite && (bool)texture)
		{
			return sprite;
		}
		try
		{
			ReleaseArtwork();
			using (Stream stream = typeof(TarkovDisc).Assembly.GetManifestResourceStream("Gfl2.ElmoAudio.TarkovDisc.png"))
			{
				if (stream == null || stream.Length > 1048576)
				{
					throw new InvalidDataException("record cover");
				}
				using BinaryReader binaryReader = new BinaryReader(stream);
				texture = new Texture2D(424, 424, TextureFormat.RGBA32, mipChain: true, linear: false);
				if (!texture.LoadImage(binaryReader.ReadBytes((int)stream.Length), markNonReadable: true) || texture.width != 424 || texture.height != 424)
				{
					throw new InvalidDataException("record size");
				}
			}
			texture.name = "Img_MusicAlbum_Tarkov";
			texture.wrapMode = TextureWrapMode.Clamp;
			texture.filterMode = FilterMode.Bilinear;
			texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
			sprite = Sprite.Create(texture, new Rect(0f, 0f, 424f, 424f), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect);
			sprite.name = "Img_MusicAlbum_Tarkov";
			sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
			return sprite;
		}
		catch (Exception ex)
		{
			ReleaseArtwork();
			Frontend = false;
			owner.Warn("Tarkov artwork unavailable: " + ex.Message);
			return null;
		}
	}

	private void ReleaseArtwork()
	{
		if ((bool)sprite)
		{
			UnityEngine.Object.Destroy(sprite);
		}
		if ((bool)texture)
		{
			UnityEngine.Object.Destroy(texture);
		}
		sprite = null;
		texture = null;
	}

	public void Dispose()
	{
		Invalidate();
		ReleaseArtwork();
	}
}
