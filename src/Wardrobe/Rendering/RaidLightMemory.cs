using System;
using System.IO;
using System.Text;
using BepInEx;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal sealed class RaidLightMemory
{
	private readonly string file;

	private readonly int count;

	private double nextCapture;

	private double nextWrite;

	private bool dirty;

	private bool warned;

	internal RaidLightSample Value { get; private set; }

	internal RaidLightMemory(int count)
	{
		this.count = count;
		file = Path.Combine(BepInEx.Paths.CachePath, "gfl2-destroyer-raid-light-v1.json");
		try
		{
			if (File.Exists(file))
			{
				RaidLightSample raidLightSample = WardrobeJson.FromJson<RaidLightSample>(File.ReadAllText(file));
				if (Usable(raidLightSample))
				{
					Value = raidLightSample;
				}
			}
		}
		catch (IOException)
		{
		}
		catch (ArgumentException)
		{
		}
	}

	private bool Usable(RaidLightSample v)
	{
		if (v != null && v.version == 1)
		{
			float[] irradiance = v.irradiance;
			if (irradiance != null && irradiance.Length == 27 && v.weights?.Length == count)
			{
				Vector4[] position = v.position;
				if (position != null && position.Length == 4)
				{
					Vector4[] color = v.color;
					if (color != null && color.Length == 4)
					{
						Vector4[] attenuation = v.attenuation;
						if (attenuation != null && attenuation.Length == 4)
						{
							Vector4[] spotDirection = v.spotDirection;
							if (spotDirection != null && spotDirection.Length == 4 && !(v.direction.sqrMagnitude < 0.001f))
							{
								float num = 0f;
								float[] weights = v.weights;
								foreach (float num2 in weights)
								{
									if (float.IsNaN(num2) || num2 < 0f || num2 > 1.001f)
									{
										return false;
									}
									num += num2;
								}
								if (Mathf.Abs(num - 1f) < 0.005f)
								{
									return !float.IsNaN(v.key.sqrMagnitude);
								}
								return false;
							}
						}
					}
				}
			}
		}
		return false;
	}

	internal static Quaternion Basis(ICharacterRenderAnchor a)
	{
		if (a is OriginalRig originalRig)
		{
			return Quaternion.LookRotation(originalRig.StageDirection(Vector3.forward), originalRig.StageDirection(Vector3.up));
		}
		return a.LightHead.rotation;
	}

	internal static SphericalHarmonicsL2 Rotate(SphericalHarmonicsL2 source, Quaternion rotation)
	{
		SphericalHarmonicsL2 result = default(SphericalHarmonicsL2);
		Matrix4x4 matrix4x = Matrix4x4.Rotate(rotation);
		for (int i = 0; i < 3; i++)
		{
			result[i, 0] = source[i, 0];
			Vector3 vector = rotation * new Vector3(source[i, 3], source[i, 1], source[i, 2]);
			result[i, 3] = vector.x;
			result[i, 1] = vector.y;
			result[i, 2] = vector.z;
			float num = source[i, 6];
			float num2 = source[i, 8];
			Matrix4x4 zero = Matrix4x4.zero;
			zero.m00 = num2 - num;
			zero.m11 = 0f - num2 - num;
			zero.m22 = 2f * num;
			zero.m01 = (zero.m10 = source[i, 4] * 0.5f);
			zero.m12 = (zero.m21 = source[i, 5] * 0.5f);
			zero.m20 = (zero.m02 = source[i, 7] * 0.5f);
			Matrix4x4 matrix4x2 = matrix4x * zero * matrix4x.transpose;
			result[i, 4] = 2f * matrix4x2.m01;
			result[i, 5] = 2f * matrix4x2.m12;
			result[i, 6] = matrix4x2.m22 * 0.5f;
			result[i, 7] = 2f * matrix4x2.m20;
			result[i, 8] = (matrix4x2.m00 - matrix4x2.m11) * 0.5f;
		}
		return result;
	}

	internal void Capture(SubjectEnvironment state, EnvironmentSample env, double now, bool hasDisplayGrade, bool displayOwnsTone, Vector2 highlightRange)
	{
		if (now < nextCapture)
		{
			return;
		}
		nextCapture = now + 0.12;
		if (Value == null)
		{
			Value = new RaidLightSample
			{
				weights = new float[count]
			};
		}
		RaidLightSample value = Value;
		value.surfaceResponse = 3;
		value.hasDisplayGrade = hasDisplayGrade;
		value.displayOwnsTone = displayOwnsTone;
		value.highlightRange = highlightRange;
		value.hour = env.Hour;
		value.cloud = env.Cloud;
		value.indoors = env.Interior;
		value.sky = state.Sky;
		bool flag = now - state.ReplayReadAt < 2.0;
		value.visibility = (flag ? state.ReplayVisibility : state.DirectVisibility);
		if (state.Aperture != null && state.Aperture.Texture != null)
		{
			Vector3 position = state.Anchor.LightHead.position;
			Vector3 shadowCenter = state.Anchor.ShadowCenter;
			float b = (state.Aperture.At(position) + state.Aperture.At(Vector3.Lerp(position, shadowCenter, 0.5f)) + state.Aperture.At(shadowCenter)) / 3f;
			value.visibility = Mathf.Min(value.visibility, b);
		}
		Quaternion quaternion = Quaternion.Inverse(Basis(state.Anchor));
		value.key = new Vector3(state.MainColor.r, state.MainColor.g, state.MainColor.b);
		value.direction = quaternion * state.Direction;
		value.cast = quaternion * state.CastVector;
		SphericalHarmonicsL2 sphericalHarmonicsL = Rotate(state.SH, quaternion);
		for (int i = 0; i < count; i++)
		{
			value.weights[i] = state.Mix[i];
		}
		for (int j = 0; j < 3; j++)
		{
			for (int k = 0; k < 9; k++)
			{
				value.irradiance[j * 9 + k] = sphericalHarmonicsL[j, k];
			}
		}
		for (int l = 0; l < 4; l++)
		{
			LocalLightSet.Slot slot = state.LocalLights[l];
			Vector4 position2 = slot.Position;
			Vector3 vector = quaternion * ((Vector3)position2 - ((position2.w == 0f) ? Vector3.zero : state.Anchor.ShadowCenter));
			value.position[l] = new Vector4(vector.x, vector.y, vector.z, position2.w);
			value.color[l] = slot.Color * (state.LocalResponse.DiffuseOnly[l] ? 0f : (slot.Weight * state.LocalResponse.Contribution(l))) * ((flag && slot.Source != null && slot.Source.GetInstanceID() == state.ReplayLightIds[l]) ? state.ReplayLocalVisibility[l] : 1f);
			value.attenuation[l] = slot.Attenuation;
			value.attenuation[l].y = state.LocalResponse.Shoulder[l];
			value.spotDirection[l] = quaternion * slot.Direction;
		}
		dirty = true;
		if (now >= nextWrite)
		{
			nextWrite = now + 30.0;
			Save();
		}
	}

	internal void Save(bool synchronous = false)
	{
		if (!dirty || Value == null)
		{
			return;
		}
		try
		{
			byte[] bytes = Encoding.UTF8.GetBytes(WardrobeJson.ToJson(Value));
			Action<Exception> onError = delegate(Exception e)
			{
				if (!warned)
				{
					warned = true;
					Plugin.Log.LogWarning("Unable to save the last raid lighting: " + e.Message);
				}
			};
			if (synchronous)
			{
				AsyncFileReplace.FlushPathSync(file, bytes, onError, "LightMemory");
			}
			else
			{
				AsyncFileReplace.Enqueue(file, bytes, onError, "LightMemory");
			}
			dirty = false;
		}
		catch (Exception ex)
		{
			if (!warned)
			{
				warned = true;
				Plugin.Log.LogWarning("Unable to save the last raid lighting: " + ex.Message);
			}
		}
	}
}
