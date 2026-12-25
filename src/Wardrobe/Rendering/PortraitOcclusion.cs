using System.Collections.Generic;
using UnityEngine;
using UnityStandardAssets.CinematicEffects;

namespace Gfl2.Destroyer.Rendering;

internal static class PortraitOcclusion
{
	private sealed class View
	{
		internal AmbientOcclusion Effect;

		internal AmbientOcclusion.Settings Original;

		internal readonly AmbientOcclusion.Settings Local = new AmbientOcclusion.Settings();
	}

	private static readonly Dictionary<Camera, View> views = new Dictionary<Camera, View>();

	internal static void Update(Camera cam, float eyeWidth)
	{
		views.TryGetValue(cam, out var value);
		if (eyeWidth <= 0f)
		{
			if (value != null)
			{
				Restore(value);
				views.Remove(cam);
			}
			return;
		}
		AmbientOcclusion ambientOcclusion = ((value != null && value.Effect != null) ? value.Effect : cam.GetComponent<AmbientOcclusion>());
		if (ambientOcclusion == null || !ambientOcclusion.enabled || ambientOcclusion.settings == null)
		{
			if (value != null)
			{
				Restore(value);
				views.Remove(cam);
			}
			return;
		}
		if (value == null)
		{
			value = new View
			{
				Effect = ambientOcclusion,
				Original = ambientOcclusion.settings
			};
			views.Add(cam, value);
		}
		if (ambientOcclusion.settings != value.Local)
		{
			value.Original = ambientOcclusion.settings;
		}
		AmbientOcclusion.Settings original = value.Original;
		AmbientOcclusion.Settings local = value.Local;
		float t = Mathf.InverseLerp(0.045f, 0.19f, eyeWidth);
		local.intensity = original.intensity * Mathf.Lerp(0.8f, 0.4f, t);
		local.radius = original.radius * Mathf.Lerp(0.85f, 0.54f, t);
		local.cutOffDistance = original.cutOffDistance;
		local.sampleCount = original.sampleCount;
		local.sampleCountValue = original.sampleCountValue;
		local.downsampling = original.downsampling;
		local.ambientOnly = original.ambientOnly;
		local.occlusionSource = original.occlusionSource;
		local.debug = original.debug;
		ambientOcclusion.settings = local;
	}

	private static void Restore(View v)
	{
		if (v.Effect != null && v.Effect.settings == v.Local)
		{
			v.Effect.settings = v.Original;
		}
	}

	internal static void Reset()
	{
		foreach (View value in views.Values)
		{
			Restore(value);
		}
		views.Clear();
	}

	internal static void Release(Camera camera)
	{
		if ((object)camera != null)
		{
			View value;
			if (camera == null)
			{
				PruneDead();
			}
			else if (views.TryGetValue(camera, out value))
			{
				Restore(value);
				views.Remove(camera);
			}
		}
	}

	internal static void PruneDead()
	{
		EftSceneBridge.PruneDeadKeys(views, Restore);
	}
}
