using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.NextObservedPlayer;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

internal static class EftSceneBridge
{
	internal static bool EnemyCrowdLod = true;

	private static readonly Dictionary<Camera, RenderTexture> solarMasks = new Dictionary<Camera, RenderTexture>();

	private static CommandBuffer solarCopyBuffer;

	private static Light hookedSun;

	private static bool maskFormatResolved;

	private static RenderTextureFormat maskFormat;

	private static readonly Dictionary<int, Light> registeredLights = new Dictionary<int, Light>(512);

	private static Light[] lightSnapshot;

	private static float nextLightCleanup;

	private static readonly List<Light> incrementalScratch = new List<Light>(8);

	private static readonly List<KeyValuePair<int, Light>> globalOrDynamicLights = new List<KeyValuePair<int, Light>>(64);

	private static readonly List<Light> dynamicVertexLights = new List<Light>(32);

	private static readonly Dictionary<long, List<Light>> staticLightGrid = new Dictionary<long, List<Light>>(256);

	private static readonly Dictionary<long, List<Light>> staticVertexGrid = new Dictionary<long, List<Light>>(128);

	private static readonly List<Light> queryLightsScratch = new List<Light>(64);

	private static readonly HashSet<int> querySeenIds = new HashSet<int>();

	private const float LightCellSize = 16f;

	private const float InvLightCellSize = 0.0625f;

	private static GameWorld trackedWorld;

	private static float nextFullLightScanAt;

	private static Camera trackedLightCamera;

	private static float nextCameraLightScanAt;

	private static int lastCameraChildren = -1;

	private static int lastCameraDescendants = -1;

	private static int lastCameraLightFrame = -1;

	private static bool pendingDelayedWorldLightScan;

	internal static Light[] ActiveSceneLights
	{
		get
		{
			if (lightSnapshot == null)
			{
				lightSnapshot = new Light[registeredLights.Count];
				registeredLights.Values.CopyTo(lightSnapshot, 0);
			}
			return lightSnapshot;
		}
	}

	internal static Light ActiveShadowSun => hookedSun;

	private static long LightCellKey(int cx, int cz)
	{
		return ((long)cx << 32) ^ (uint)cz;
	}

	private static bool IsLikelyDynamicLight(Light l)
	{
		if (l == null)
		{
			return false;
		}
		if (l.type == LightType.Directional || l.range >= 32f)
		{
			return true;
		}
		if (l.GetComponentInParent<Camera>(includeInactive: true) != null)
		{
			return true;
		}
		Transform root = l.transform.root;
		if (root == null)
		{
			return false;
		}
		if (!(root.GetComponent<Player>() != null))
		{
			return root.GetComponent<ObservedPlayerView>() != null;
		}
		return true;
	}

	private static void InsertStaticLightToGrid(Dictionary<long, List<Light>> grid, Light l)
	{
		Vector3 position = l.transform.position;
		float num = l.range + 2.2f;
		int num2 = Mathf.FloorToInt((position.x - num) * 0.0625f);
		int num3 = Mathf.FloorToInt((position.x + num) * 0.0625f);
		int num4 = Mathf.FloorToInt((position.z - num) * 0.0625f);
		int num5 = Mathf.FloorToInt((position.z + num) * 0.0625f);
		for (int i = num4; i <= num5; i++)
		{
			for (int j = num2; j <= num3; j++)
			{
				long key = LightCellKey(j, i);
				if (!grid.TryGetValue(key, out var value))
				{
					value = (grid[key] = new List<Light>(8));
				}
				value.Add(l);
			}
		}
	}

	internal static IList<Light> QueryNearbySceneLights(Vector3 pos)
	{
		queryLightsScratch.Clear();
		for (int i = 0; i < globalOrDynamicLights.Count; i++)
		{
			Light value = globalOrDynamicLights[i].Value;
			if (value != null)
			{
				queryLightsScratch.Add(value);
			}
		}
		int cx = Mathf.FloorToInt(pos.x * 0.0625f);
		int cz = Mathf.FloorToInt(pos.z * 0.0625f);
		if (staticLightGrid.TryGetValue(LightCellKey(cx, cz), out var value2))
		{
			for (int j = 0; j < value2.Count; j++)
			{
				Light light = value2[j];
				if (light != null)
				{
					queryLightsScratch.Add(light);
				}
			}
		}
		return queryLightsScratch;
	}

	internal static bool IsRaidWorldCamera(Camera cam)
	{
		if (cam == null || !Singleton<GameWorld>.Instantiated || !CameraManager.Exist)
		{
			return false;
		}
		CameraManager instance = CameraManager.Instance;
		if (instance == null)
		{
			return false;
		}
		if (cam == instance.Camera)
		{
			return true;
		}
		if (instance.OpticCameraManager != null)
		{
			return cam == instance.OpticCameraManager.Camera;
		}
		return false;
	}

	internal static bool IsOpticCamera(Camera cam)
	{
		if (cam == null || !Singleton<GameWorld>.Instantiated || !CameraManager.Exist)
		{
			return false;
		}
		CameraManager instance = CameraManager.Instance;
		if (instance?.OpticCameraManager != null)
		{
			return cam == instance.OpticCameraManager.Camera;
		}
		return false;
	}

	internal static void SyncSolarShadowHook(Light desiredSun)
	{
		Light light = ((desiredSun != null && desiredSun.isActiveAndEnabled && desiredSun.type == LightType.Directional) ? desiredSun : null);
		if ((object)light == hookedSun)
		{
			return;
		}
		if (hookedSun != null && solarCopyBuffer != null)
		{
			hookedSun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, solarCopyBuffer);
		}
		hookedSun = light;
		if (hookedSun == null)
		{
			solarCopyBuffer?.Clear();
			return;
		}
		if (solarCopyBuffer == null)
		{
			solarCopyBuffer = new CommandBuffer
			{
				name = "Destroyer Solar Shadow Mask Bridge"
			};
		}
		solarCopyBuffer.Clear();
		hookedSun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, solarCopyBuffer);
	}

	internal static RenderTexture PrepareCameraSolarMask(Camera cam, bool raidCamera, Light sun)
	{
		if (!raidCamera || cam == null || sun == null || sun.shadows == LightShadows.None || QualitySettings.shadows == ShadowQuality.Disable)
		{
			solarCopyBuffer?.Clear();
			return null;
		}
		SyncSolarShadowHook(sun);
		if (solarCopyBuffer == null || hookedSun == null)
		{
			return null;
		}
		RenderTexture renderTexture = EnsureCameraMaskTarget(cam);
		solarCopyBuffer.Clear();
		solarCopyBuffer.Blit(BuiltinRenderTextureType.CurrentActive, renderTexture);
		return renderTexture;
	}

	internal static void RecordSolarMaskDefaultClear(CommandBuffer prepassBuffer, RenderTexture maskRt)
	{
		if (prepassBuffer != null && !(maskRt == null))
		{
			prepassBuffer.SetRenderTarget(maskRt);
			prepassBuffer.ClearRenderTarget(clearDepth: false, clearColor: true, new Color(1f, -1f, 0f, 1f));
		}
	}

	internal static RenderTexture GetSolarShadowMask(Camera cam)
	{
		if (cam == null || hookedSun == null || hookedSun.shadows == LightShadows.None || QualitySettings.shadows == ShadowQuality.Disable)
		{
			return null;
		}
		if (!solarMasks.TryGetValue(cam, out var value) || !(value != null) || !value.IsCreated())
		{
			return null;
		}
		return value;
	}

	private static RenderTexture EnsureCameraMaskTarget(Camera cam)
	{
		if (!maskFormatResolved)
		{
			maskFormat = (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf) ? RenderTextureFormat.RGHalf : RenderTextureFormat.ARGBHalf);
			maskFormatResolved = true;
		}
		int num = ((cam.targetTexture != null) ? cam.targetTexture.width : Mathf.Max(1, cam.scaledPixelWidth));
		int num2 = ((cam.targetTexture != null) ? cam.targetTexture.height : Mathf.Max(1, cam.scaledPixelHeight));
		if (solarMasks.TryGetValue(cam, out var value) && value != null && value.width == num && value.height == num2 && value.IsCreated())
		{
			return value;
		}
		if (value != null)
		{
			value.Release();
			UnityEngine.Object.Destroy(value);
		}
		RenderTexture renderTexture = new RenderTexture(num, num2, 0, maskFormat, RenderTextureReadWrite.Linear)
		{
			name = "Destroyer Solar Mask " + cam.name,
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp
		};
		renderTexture.Create();
		solarMasks[cam] = renderTexture;
		return renderTexture;
	}

	internal static void ReleaseCamera(Camera cam)
	{
		if ((object)cam == null)
		{
			return;
		}
		if (cam == null)
		{
			PruneDeadCameras();
			return;
		}
		PortraitOcclusion.Release(cam);
		if (solarMasks.TryGetValue(cam, out var value))
		{
			if (value != null)
			{
				value.Release();
				UnityEngine.Object.Destroy(value);
			}
			solarMasks.Remove(cam);
		}
	}

	internal static void PruneDeadCameras()
	{
		PortraitOcclusion.PruneDead();
		PruneDeadKeys(solarMasks, delegate(RenderTexture rt)
		{
			if (rt != null)
			{
				rt.Release();
				UnityEngine.Object.Destroy(rt);
			}
		});
	}

	internal static void ShutdownSolarBridge()
	{
		SyncSolarShadowHook(null);
		if (solarCopyBuffer != null)
		{
			solarCopyBuffer.Release();
			solarCopyBuffer = null;
		}
		foreach (KeyValuePair<Camera, RenderTexture> solarMask in solarMasks)
		{
			if (solarMask.Value != null)
			{
				solarMask.Value.Release();
				UnityEngine.Object.Destroy(solarMask.Value);
			}
		}
		solarMasks.Clear();
		PortraitOcclusion.Reset();
	}

	internal static void PruneDeadKeys<TKey, TValue>(Dictionary<TKey, TValue> map, Action<TValue> onRemove = null) where TKey : UnityEngine.Object
	{
		if (map == null || map.Count == 0)
		{
			return;
		}
		List<KeyValuePair<TKey, TValue>> list = null;
		foreach (KeyValuePair<TKey, TValue> item in map)
		{
			if (item.Key == null)
			{
				(list ?? (list = new List<KeyValuePair<TKey, TValue>>(4))).Add(item);
			}
		}
		if (list == null)
		{
			return;
		}
		for (int i = 0; i < list.Count; i++)
		{
			if (map.Remove(list[i].Key))
			{
				onRemove?.Invoke(list[i].Value);
			}
		}
	}

	private static void RefreshCameraLights()
	{
		if (lastCameraLightFrame == Time.frameCount)
		{
			return;
		}
		lastCameraLightFrame = Time.frameCount;
		Camera camera = ((!CameraManager.Exist) ? null : CameraManager.Instance?.Camera);
		if (camera == null)
		{
			trackedLightCamera = null;
			return;
		}
		bool flag = BattleLighting.Enabled && BattleLighting.ResponsiveLights;
		if (flag && Time.unscaledTime >= nextLightCleanup)
		{
			nextLightCleanup = Time.unscaledTime + 0.5f;
			DropDestroyedLights();
		}
		Transform transform = camera.transform;
		bool flag2 = flag && (transform.childCount != lastCameraChildren || transform.hierarchyCount != lastCameraDescendants);
		if (!(camera == trackedLightCamera) || flag2 || !(Time.unscaledTime < nextCameraLightScanAt))
		{
			trackedLightCamera = camera;
			lastCameraChildren = transform.childCount;
			lastCameraDescendants = transform.hierarchyCount;
			nextCameraLightScanAt = Time.unscaledTime + 0.2f;
			RegisterDynamicLightsUnder(camera);
		}
	}

	internal static void RefreshSceneLightRegistry()
	{
		GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
		if ((object)gameWorld == trackedWorld)
		{
			if (!pendingDelayedWorldLightScan || Time.unscaledTime < nextFullLightScanAt)
			{
				if (gameWorld != null)
				{
					RefreshCameraLights();
				}
				return;
			}
			pendingDelayedWorldLightScan = false;
		}
		else
		{
			trackedWorld = gameWorld;
			trackedLightCamera = null;
			lastCameraLightFrame = -1;
			pendingDelayedWorldLightScan = gameWorld != null;
			nextFullLightScanAt = Time.unscaledTime + 6f;
		}
		Light[] array = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
		registeredLights.Clear();
		lightSnapshot = null;
		incrementalScratch.Clear();
		globalOrDynamicLights.Clear();
		dynamicVertexLights.Clear();
		staticLightGrid.Clear();
		staticVertexGrid.Clear();
		for (int i = 0; i < array.Length; i++)
		{
			RegisterLight(array[i], dynamicRoot: false);
		}
	}

	private static void RegisterLight(Light lamp, bool dynamicRoot)
	{
		if (!IsEligibleSceneLight(lamp))
		{
			return;
		}
		int instanceID = lamp.GetInstanceID();
		if (registeredLights.ContainsKey(instanceID))
		{
			return;
		}
		registeredLights.Add(instanceID, lamp);
		lightSnapshot = null;
		bool flag = dynamicRoot || IsLikelyDynamicLight(lamp);
		if (flag)
		{
			globalOrDynamicLights.Add(new KeyValuePair<int, Light>(instanceID, lamp));
		}
		else
		{
			InsertStaticLightToGrid(staticLightGrid, lamp);
		}
		if (lamp.renderMode == LightRenderMode.ForceVertex && lamp.type != LightType.Directional)
		{
			if (flag)
			{
				dynamicVertexLights.Add(lamp);
			}
			else
			{
				InsertStaticLightToGrid(staticVertexGrid, lamp);
			}
		}
	}

	private static void DropDestroyedLights()
	{
		int num = 0;
		for (int i = 0; i < globalOrDynamicLights.Count; i++)
		{
			KeyValuePair<int, Light> value = globalOrDynamicLights[i];
			if (value.Value == null)
			{
				registeredLights.Remove(value.Key);
				continue;
			}
			if (num != i)
			{
				globalOrDynamicLights[num] = value;
			}
			num++;
		}
		if (num != globalOrDynamicLights.Count)
		{
			globalOrDynamicLights.RemoveRange(num, globalOrDynamicLights.Count - num);
			dynamicVertexLights.RemoveAll((Light lamp) => lamp == null);
			lightSnapshot = null;
		}
	}

	internal static void RegisterDynamicLightsUnder(Component root)
	{
		if (!(root == null))
		{
			incrementalScratch.Clear();
			root.GetComponentsInChildren(includeInactive: true, incrementalScratch);
			for (int i = 0; i < incrementalScratch.Count; i++)
			{
				RegisterLight(incrementalScratch[i], dynamicRoot: true);
			}
			incrementalScratch.Clear();
		}
	}

	private static bool IsEligibleSceneLight(Light l)
	{
		if (l == null)
		{
			return false;
		}
		LightType type = l.type;
		if (type != LightType.Point && type != LightType.Spot && type != LightType.Directional)
		{
			return false;
		}
		LightBakingOutput bakingOutput = l.bakingOutput;
		if (bakingOutput.isBaked)
		{
			return bakingOutput.lightmapBakeType != LightmapBakeType.Baked;
		}
		return true;
	}

	internal static void AccumulateOverflowVertexFill(Vector3 samplePos, int receiverMask, LocalLightSet analyticalSet, float referenceWhite, ref SphericalHarmonicsL2 sh)
	{
		int cx = Mathf.FloorToInt(samplePos.x * 0.0625f);
		int cz = Mathf.FloorToInt(samplePos.z * 0.0625f);
		staticVertexGrid.TryGetValue(LightCellKey(cx, cz), out var value);
		int num = value?.Count ?? 0;
		int count = dynamicVertexLights.Count;
		if (num == 0 && count == 0)
		{
			return;
		}
		int num2 = ((analyticalSet != null && analyticalSet[0].Weight > 0.05f && analyticalSet[0].Source != null) ? analyticalSet[0].Source.GetInstanceID() : 0);
		int num3 = ((analyticalSet != null && analyticalSet[1].Weight > 0.05f && analyticalSet[1].Source != null) ? analyticalSet[1].Source.GetInstanceID() : 0);
		int num4 = ((analyticalSet != null && analyticalSet[2].Weight > 0.05f && analyticalSet[2].Source != null) ? analyticalSet[2].Source.GetInstanceID() : 0);
		int num5 = ((analyticalSet != null && analyticalSet[3].Weight > 0.05f && analyticalSet[3].Source != null) ? analyticalSet[3].Source.GetInstanceID() : 0);
		float num6 = 0f;
		float num7 = Mathf.Max(0.02f, referenceWhite * 0.24f);
		int num8 = num + count;
		for (int i = 0; i < num8; i++)
		{
			Light light = ((i < num) ? value[i] : dynamicVertexLights[i - num]);
			if (light == null || !light.isActiveAndEnabled || light.intensity <= 0f || (light.cullingMask & receiverMask) == 0)
			{
				continue;
			}
			int instanceID = light.GetInstanceID();
			if (instanceID == num2 || instanceID == num3 || instanceID == num4 || instanceID == num5)
			{
				continue;
			}
			Vector3 vector = light.transform.position - samplePos;
			float sqrMagnitude = vector.sqrMagnitude;
			float num9 = Mathf.Max(0.0001f, light.range * light.range);
			if (sqrMagnitude >= num9 || sqrMagnitude < 1E-06f)
			{
				continue;
			}
			float num10 = LocalLightSet.Falloff(light, samplePos);
			if (num10 <= 0.0005f)
			{
				continue;
			}
			Color color = light.color.linear * (light.intensity * num10);
			if (light.useColorTemperature && GraphicsSettings.lightsUseColorTemperature)
			{
				color *= Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature);
			}
			float num11 = color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f;
			if (!(num11 <= 0.0002f))
			{
				float num12 = num7 - num6;
				if (num12 <= 0.0005f)
				{
					break;
				}
				float num13 = num11 * num12 / (num11 + num12);
				float num14 = num13 / num11;
				num6 += num13;
				Vector3 direction = vector * (1f / Mathf.Sqrt(sqrMagnitude));
				sh.AddDirectionalLight(direction, color * num14, 0.22f);
			}
		}
	}

	internal static Transform FindSkeletonBone(SkinnedMeshRenderer r, string exactName)
	{
		if (r == null || string.IsNullOrEmpty(exactName))
		{
			return null;
		}
		Transform[] bones = r.bones;
		if (bones != null)
		{
			for (int i = 0; i < bones.Length; i++)
			{
				if (bones[i] != null && bones[i].name == exactName)
				{
					return bones[i];
				}
			}
		}
		return null;
	}
}
