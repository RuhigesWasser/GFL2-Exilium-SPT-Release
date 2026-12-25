using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Tarkov.CharacterRendering;
using UnityEngine;

namespace Gfl2.Destroyer.Rendering;

internal sealed class SourceEnvironments : IDisposable
{
	internal readonly Shader Uber;

	internal readonly Shader Opaque;

	internal readonly Shader Final;

	internal readonly Shader Bloom;

	internal readonly Shader Temporal;

	internal readonly Shader LutBuilder;

	internal readonly Shader Shaft;

	internal readonly ComputeShader Gtao;

	private readonly AssetBundle assets;

	private readonly Dictionary<string, SourceEnvironment> scenes = new Dictionary<string, SourceEnvironment>();

	private readonly Dictionary<string, Texture> textures = new Dictionary<string, Texture>();

	internal readonly SourceEnvironment[] Profiles;

	internal readonly int[] GradeIndices;

	internal readonly List<SourceEnvironment> Grades = new List<SourceEnvironment>();

	internal readonly EnvironmentSchedule Schedule;

	private readonly string[] ids;

	internal IEnvironmentInput WorldReader = new EftEnvironmentReader();

	internal AuthoredPost WorldSampling
	{
		get
		{
			if (!string.IsNullOrEmpty(Schedule.bands[0].outside))
			{
				return scenes[Schedule.bands[0].outside].post;
			}
			return Profiles[0].post;
		}
	}

	internal SourceEnvironment Preview => scenes[Schedule.preview];

	internal EnvironmentMixer NewMixer()
	{
		return new EnvironmentMixer(ids, Schedule);
	}

	internal SourceEnvironments(string folder)
	{
		SourceEnvironmentSet sourceEnvironmentSet = WardrobeJson.FromJson<SourceEnvironmentSet>(File.ReadAllText(Path.Combine(folder, "source-environments.json")));
		if (sourceEnvironmentSet == null || sourceEnvironmentSet.scenes == null || sourceEnvironmentSet.scenes.Length == 0)
		{
			throw new InvalidDataException("No source lighting profiles");
		}
		Schedule = sourceEnvironmentSet.schedule ?? LegacySchedule(sourceEnvironmentSet.clock);
		Profiles = sourceEnvironmentSet.scenes;
		ids = new string[Profiles.Length];
		GradeIndices = new int[Profiles.Length];
		for (int i = 0; i < Profiles.Length; i++)
		{
			SourceEnvironment scene = Profiles[i];
			if (scene.lighting == null || scene.lighting.samples == null || scene.lighting.samples.Length == 0 || scene.post == null || scene.post.film == null || scene.post.film.Length != 5)
			{
				throw new InvalidDataException("Incomplete lighting profile " + scene.id);
			}
			scenes.Add(scene.id, scene);
			ids[i] = scene.id;
			int num = Grades.FindIndex((SourceEnvironment g) => SameGrade(g.post, scene.post));
			if (num < 0)
			{
				num = Grades.Count;
				Grades.Add(scene);
			}
			GradeIndices[i] = num;
		}
		NewMixer();
		assets = AssetBundle.LoadFromFile(Path.Combine(folder, "source-camera.bundle"));
		if (assets == null)
		{
			throw new InvalidDataException("Native PC camera assets could not be opened");
		}
		try
		{
			Uber = LoadShader("uber");
			Opaque = LoadShader("opaque");
			Final = LoadShader("final");
			Bloom = LoadShader("bloom");
			Temporal = LoadShader("taa");
			LutBuilder = LoadShader("lut");
			Shaft = LoadShader("shaft");
			Gtao = assets.LoadAsset<ComputeShader>("assets/destroyer/native-scene/gtao.compute");
			ReadImages(Path.Combine(folder, "source-images.bin"));
			foreach (SourceEnvironment value in scenes.Values)
			{
				SourceProbe[] samples = value.lighting.samples;
				foreach (SourceProbe sourceProbe in samples)
				{
					RequireImage(sourceProbe.cube);
				}
				RequireImage(value.post.lookup);
			}
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	private Shader LoadShader(string key)
	{
		Shader shader = assets.LoadAsset<Shader>("assets/destroyer/native-scene/" + key + ".shader");
		if (shader == null || !shader.isSupported)
		{
			throw new InvalidDataException("Missing original camera shader " + key);
		}
		return shader;
	}

	private void RequireImage(string key)
	{
		if (!string.IsNullOrEmpty(key) && !textures.ContainsKey(key))
		{
			throw new InvalidDataException("Missing source image " + key);
		}
	}

	private void ReadImages(string path)
	{
		using FileStream fileStream = File.OpenRead(path);
		using BinaryReader binaryReader = new BinaryReader(fileStream);
		if (Encoding.ASCII.GetString(binaryReader.ReadBytes(8)) != "DSENV001")
		{
			throw new InvalidDataException("Unknown environment image pack");
		}
		int num = binaryReader.ReadInt32();
		if (num < 1 || num > 128)
		{
			throw new InvalidDataException("Invalid source image count");
		}
		for (int i = 0; i < num; i++)
		{
			int num2 = binaryReader.ReadUInt16();
			if (num2 < 1 || num2 > 192)
			{
				throw new InvalidDataException("Invalid image identifier");
			}
			string text = Encoding.UTF8.GetString(binaryReader.ReadBytes(num2));
			int num3 = binaryReader.ReadByte();
			int num4 = binaryReader.ReadInt32();
			int num5 = binaryReader.ReadInt32();
			int num6 = binaryReader.ReadInt32();
			TextureFormat textureFormat = (TextureFormat)binaryReader.ReadInt32();
			bool linear = binaryReader.ReadInt32() == 0;
			FilterMode filterMode = (FilterMode)binaryReader.ReadInt32();
			TextureWrapMode wrapModeU = (TextureWrapMode)binaryReader.ReadInt32();
			TextureWrapMode wrapModeV = (TextureWrapMode)binaryReader.ReadInt32();
			int anisoLevel = binaryReader.ReadInt32();
			float mipMapBias = binaryReader.ReadSingle();
			int num7 = binaryReader.ReadInt32();
			if (num4 < 1 || num5 < 1 || num4 > 4096 || num5 > 4096 || num6 < 1 || num6 > 13 || num7 < 1 || num7 > 67108864 || num7 > fileStream.Length - fileStream.Position || textures.ContainsKey(text))
			{
				throw new InvalidDataException("Invalid source image " + text);
			}
			byte[] data = binaryReader.ReadBytes(num7);
			Texture texture;
			if (num3 == 6 && textureFormat == TextureFormat.BC6H && num4 == num5)
			{
				if (!SystemInfo.SupportsTextureFormat(textureFormat))
				{
					throw new NotSupportedException("The map reflection requires BC6H");
				}
				Cubemap cubemap = new Cubemap(num4, textureFormat, num6 > 1);
				textures.Add(text, cubemap);
				if (cubemap.mipmapCount != num6)
				{
					throw new InvalidDataException("Cubemap mip count: " + text);
				}
				int num8 = 0;
				for (int j = 0; j < 6; j++)
				{
					for (int k = 0; k < num6; k++)
					{
						int num9 = (Mathf.Max(1, num4 >> k) + 3) / 4;
						int num10 = num9 * num9 * 16;
						if (num10 > num7 - num8)
						{
							throw new InvalidDataException("Cubemap face size: " + text);
						}
						cubemap.SetPixelData(data, k, (CubemapFace)j, num8);
						num8 += num10;
					}
				}
				if (num8 != num7)
				{
					throw new InvalidDataException("Unconsumed cubemap data: " + text);
				}
				cubemap.Apply(updateMipmaps: false, makeNoLongerReadable: true);
				texture = cubemap;
			}
			else
			{
				if (num3 != 1 || textureFormat != TextureFormat.RGB24 || num6 != 1 || num7 != num4 * num5 * 3)
				{
					throw new InvalidDataException("Unexpected native surface format for " + text);
				}
				Texture2D texture2D = new Texture2D(num4, num5, textureFormat, mipChain: false, linear);
				textures.Add(text, texture2D);
				texture2D.LoadRawTextureData(data);
				texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
				texture = texture2D;
			}
			texture.name = text;
			texture.filterMode = filterMode;
			texture.wrapModeU = wrapModeU;
			texture.wrapModeV = wrapModeV;
			texture.anisoLevel = anisoLevel;
			texture.mipMapBias = mipMapBias;
		}
		if (fileStream.Position != fileStream.Length)
		{
			throw new InvalidDataException("Trailing source-image data");
		}
	}

	internal Texture TextureFor(string key)
	{
		if (string.IsNullOrEmpty(key) || !textures.TryGetValue(key, out var value))
		{
			return null;
		}
		return value;
	}

	internal SourceEnvironment Get(string id)
	{
		return scenes[id];
	}

	internal static Vector3 Vec(float[] a)
	{
		return new Vector3(a[0], a[1], a[2]);
	}

	internal static Color Rgb(float[] a)
	{
		return new Color(a[0], a[1], a[2], 1f);
	}

	internal static Color LinearKey(AuthoredLight l)
	{
		return Rgb(l.color).linear * l.key;
	}

	private static EnvironmentSchedule LegacySchedule(float[] clock)
	{
		if (clock == null || clock.Length != 3)
		{
			throw new InvalidDataException("Missing original scene clock");
		}
		EnvironmentSchedule environmentSchedule = new EnvironmentSchedule();
		environmentSchedule.preview = "studio";
		environmentSchedule.halfLife = 0.55f;
		environmentSchedule.bands = new EnvironmentBand[3]
		{
			new EnvironmentBand
			{
				hour = clock[0],
				transitionHours = 1f,
				outside = "day",
				overcast = "cloud",
				inside = "inside"
			},
			new EnvironmentBand
			{
				hour = clock[1],
				transitionHours = 0.8f,
				outside = "dusk",
				inside = "inside"
			},
			new EnvironmentBand
			{
				hour = clock[2],
				transitionHours = 0.8f,
				outside = "night",
				inside = "insideNight"
			}
		};
		return environmentSchedule;
	}

	private static bool Equal(float[] a, float[] b)
	{
		if (a.Length != b.Length)
		{
			return false;
		}
		for (int i = 0; i < a.Length; i++)
		{
			if (a[i] != b[i])
			{
				return false;
			}
		}
		return true;
	}

	private static bool SameGrade(AuthoredPost a, AuthoredPost b)
	{
		if (a.tone == b.tone && a.exposure == b.exposure && a.hue == b.hue && a.saturation == b.saturation && a.contrast == b.contrast && a.lookup == b.lookup && a.lookupStrength == b.lookupStrength && Equal(a.film, b.film))
		{
			return Equal(a.filter, b.filter);
		}
		return false;
	}

	internal void ProbePair(int profile, float openness, out SourceProbe a, out SourceProbe b, out float u)
	{
		SourceProbe[] samples = Profiles[profile].lighting.samples;
		float num = Mathf.Clamp01(openness) * (float)(samples.Length - 1);
		int num2 = Mathf.FloorToInt(num);
		a = samples[num2];
		b = samples[Mathf.Min(num2 + 1, samples.Length - 1)];
		u = num - (float)num2;
	}

	public void Dispose()
	{
		foreach (Texture value in textures.Values)
		{
			if (value != null)
			{
				UnityEngine.Object.Destroy(value);
			}
		}
		textures.Clear();
		if (assets != null)
		{
			assets.Unload(unloadAllLoadedObjects: true);
		}
	}
}
