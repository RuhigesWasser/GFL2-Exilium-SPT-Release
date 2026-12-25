using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.UI;
using Gfl2.Destroyer.Rendering;
using Prism.Utils;
using UnityEngine;
using UnityEngine.UI;

namespace Gfl2.Destroyer;

internal static class PreviewResources
{
	private sealed class View
	{
		internal CameraImage Image;

		internal RenderTexture Texture;

		internal int Width;

		internal int Height;

		internal int Antialiasing;

		internal RawImage Raw;

		internal FilterMode Filter;

		internal TextureWrapMode Wrap;

		internal int Aniso;

		internal bool Changed;

		internal bool Pending;

		internal bool Blocked;

		internal int NextWidth;

		internal int NextHeight;

		internal int NextAA;

		internal bool HasMips;

		internal bool AutoMips;

		internal bool HiRes;

		internal bool NextHi;

		internal float MipBias;

		internal CameraWindow Window;

		internal Vector2 VisibleSize;

		internal void StopWindow(Camera camera)
		{
			if (Window != null)
			{
				Window.End(camera);
				Window.Restore();
			}
			VisibleSize = Vector2.zero;
		}

		internal void Capture(CameraImage image, RenderTexture rt)
		{
			Image = image;
			Texture = rt;
			Raw = ((image != null) ? image.GetComponent<RawImage>() : null);
			Width = rt.width;
			Height = rt.height;
			Antialiasing = Mathf.Max(1, rt.antiAliasing);
			HasMips = rt.useMipMap;
			AutoMips = rt.autoGenerateMips;
			MipBias = rt.mipMapBias;
			HiRes = (NextHi = false);
			Filter = rt.filterMode;
			Wrap = rt.wrapMode;
			Aniso = rt.anisoLevel;
			Changed = (Pending = (Blocked = false));
		}
	}

	private sealed class StudioState
	{
		internal bool Active;

		internal bool HasLightSwitcher;

		internal bool HasInventoryStudioRig;

		internal bool AllowMSAA;

		internal RenderingPath RenderingPath;

		internal RenderTexture StandaloneTexture;

		internal int StandaloneAntialiasing;

		internal PrismEffects Prism;

		internal bool HasPrism;

		internal TonemapType TonemapType;

		internal Vector3 ToneValues;

		internal float ExposureUpperLimit;

		internal bool UseExposure;

		internal Light RimLight;

		internal Light MainLight;

		internal Light HairLight;

		internal bool HasRimColor;

		internal bool HasMainShadows;

		internal bool HasHairShadows;

		internal Color RimColor;

		internal LightShadows MainShadows;

		internal LightShadows HairShadows;
	}

	private static TonemapType DefaultStudioTonemap = TonemapType.Filmic;

	private static Vector3 DefaultStudioTone = new Vector3(7f, 0.3f, 1f);

	private static float DefaultStudioExposureUpper = 6f;

	private static bool DefaultStudioUseExposure = false;

	private static Color DefaultStudioRimColor = new Color(0.51690996f, 0.67846847f, 0.9056604f, 1f);

	private static bool baselineResolved;

	private static readonly Dictionary<Camera, View> views = new Dictionary<Camera, View>();

	private static readonly Dictionary<Camera, StudioState> studioStates = new Dictionary<Camera, StudioState>();

	private static readonly HashSet<Camera> known = new HashSet<Camera>();

	internal static int MaxEdge = 2160;

	private static int menuMaxEdge = 2160;

	private static int previewFrameStamp = -1;

	private static int previewCamerasThisFrame;

	private static int previewCamerasLastFrame;

	private static Camera firstCamera;

	private static RawImage presentationImage;

	private static readonly Vector3[] corners = new Vector3[4];

	private static bool hasPending;

	internal static bool MultiPreviewActive
	{
		get
		{
			if (previewCamerasLastFrame <= 1)
			{
				return previewCamerasThisFrame > 1;
			}
			return true;
		}
	}

	internal static bool LoadingOrMultiPreviewActive
	{
		get
		{
			if (!MultiPreviewActive)
			{
				if (Singleton<GameWorld>.Instantiated)
				{
					return !RaidWorldReady.IsReady;
				}
				return false;
			}
			return true;
		}
	}

	internal static void Configure(int limit)
	{
		menuMaxEdge = limit;
		MaxEdge = ((limit >= 6912) ? 2160 : limit);
	}

	internal static void SetPresentationImage(RawImage image)
	{
		presentationImage = image;
	}

	private static Vector2 DisplayPixels(RectTransform rect)
	{
		if (rect == null)
		{
			return Vector2.zero;
		}
		rect.GetWorldCorners(corners);
		Canvas componentInParent = rect.GetComponentInParent<Canvas>();
		Camera cam = ((componentInParent != null && componentInParent.renderMode != RenderMode.ScreenSpaceOverlay) ? componentInParent.worldCamera : null);
		Vector2 vector = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
		Vector2 vector2 = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
		return new Vector2(Mathf.Abs(vector2.x - vector.x), Mathf.Abs(vector2.y - vector.y));
	}

	internal static void End(Camera camera)
	{
		if (camera != null && views.TryGetValue(camera, out var value))
		{
			value.Window?.End(camera);
		}
	}

	internal static Vector2 OutlineSize(Camera camera, Vector2 fallback)
	{
		if (!views.TryGetValue(camera, out var value))
		{
			return fallback;
		}
		if (value.VisibleSize.x > 1f && value.VisibleSize.y > 1f)
		{
			Vector2 visibleSize = value.VisibleSize;
			return visibleSize * Mathf.Max(1f, 1080f / visibleSize.y);
		}
		if (value.Image != null || value.Texture == null)
		{
			return fallback;
		}
		float num = Mathf.Min(value.Height, Mathf.Max(1080f, Screen.height));
		return new Vector2((float)value.Width * num / (float)value.Height, num);
	}

	internal static Vector2 DisplaySize(Camera camera)
	{
		if (presentationImage != null && presentationImage.isActiveAndEnabled && presentationImage.texture == camera.targetTexture)
		{
			Vector2 result = DisplayPixels(presentationImage.rectTransform);
			if (result.x > 1f && result.y > 1f)
			{
				return result;
			}
		}
		if (views.TryGetValue(camera, out var value) && value.Image != null)
		{
			Vector2 result2 = DisplayPixels(value.Image.GetComponent<RectTransform>());
			if (result2.x > 1f && result2.y > 1f)
			{
				return result2;
			}
		}
		return new Vector2(Mathf.Max(1, camera.pixelWidth), Mathf.Max(1, camera.pixelHeight));
	}

	private static Light FindStageLight(Transform stageRoot, string relativePath)
	{
		if (stageRoot == null)
		{
			return null;
		}
		Transform transform = stageRoot.Find(relativePath);
		if (!(transform != null))
		{
			return null;
		}
		return transform.GetComponent<Light>();
	}

	private static void EnsureInventoryBaseline(Camera currentCam)
	{
		if (!baselineResolved && !(currentCam == null) && !((UnityEngine.Object)(object)currentCam.GetComponentInParent<InventoryScreen>() == null) && (!studioStates.TryGetValue(currentCam, out var value) || !value.Active))
		{
			PrismEffects component = currentCam.GetComponent<PrismEffects>();
			if (component != null)
			{
				DefaultStudioTonemap = component.tonemapType;
				DefaultStudioTone = component.toneValues;
				DefaultStudioExposureUpper = component.exposureUpperLimit;
				DefaultStudioUseExposure = component.useExposure;
			}
			Light light = FindStageLight(currentCam.transform.parent, "PlayerMVObjectLights/Main Light (2)");
			if (light != null)
			{
				DefaultStudioRimColor = light.color;
			}
			baselineResolved = true;
		}
	}

	private static void ApplyStudio(Camera cam, bool managedView)
	{
		if (cam == null || cam.orthographic)
		{
			return;
		}
		if (!studioStates.TryGetValue(cam, out var value))
		{
			Transform parent = cam.transform.parent;
			bool flag = parent != null && parent.Find("PlayerMVObjectLights") != null;
			value = new StudioState
			{
				HasLightSwitcher = (cam.GetComponent<CameraLightSwitcher>() != null),
				HasInventoryStudioRig = flag,
				Prism = (flag ? cam.GetComponent<PrismEffects>() : null),
				RimLight = (flag ? FindStageLight(parent, "PlayerMVObjectLights/Main Light (2)") : null),
				MainLight = (flag ? FindStageLight(parent, "PlayerMVObjectLights/Main Light") : null),
				HairLight = (flag ? FindStageLight(parent, "PlayerMVObjectLights/Hair Light") : null)
			};
			studioStates[cam] = value;
		}
		if (value.HasInventoryStudioRig)
		{
			EnsureInventoryBaseline(cam);
		}
		if (!value.Active)
		{
			value.AllowMSAA = cam.allowMSAA;
			value.RenderingPath = cam.renderingPath;
			if (value.HasInventoryStudioRig)
			{
				if (value.Prism != null)
				{
					value.TonemapType = value.Prism.tonemapType;
					value.ToneValues = value.Prism.toneValues;
					value.ExposureUpperLimit = value.Prism.exposureUpperLimit;
					value.UseExposure = value.Prism.useExposure;
					value.HasPrism = true;
				}
				if (value.RimLight != null)
				{
					value.RimColor = value.RimLight.color;
					value.HasRimColor = true;
				}
				if (value.MainLight != null)
				{
					value.MainShadows = value.MainLight.shadows;
					value.HasMainShadows = true;
				}
				if (value.HairLight != null)
				{
					value.HairShadows = value.HairLight.shadows;
					value.HasHairShadows = true;
				}
			}
			value.Active = true;
		}
		if (cam.allowMSAA)
		{
			cam.allowMSAA = false;
		}
		if (value.HasLightSwitcher && cam.renderingPath != RenderingPath.DeferredShading)
		{
			cam.renderingPath = RenderingPath.DeferredShading;
		}
		if (!managedView && cam.targetTexture != null && cam.targetTexture.antiAliasing > 1)
		{
			RenderTexture renderTexture = (value.StandaloneTexture = cam.targetTexture);
			value.StandaloneAntialiasing = renderTexture.antiAliasing;
			renderTexture.Release();
			renderTexture.antiAliasing = 1;
			renderTexture.Create();
			cam.targetTexture = null;
			cam.targetTexture = renderTexture;
		}
		if (!value.HasInventoryStudioRig)
		{
			return;
		}
		if (value.Prism != null)
		{
			if (value.Prism.tonemapType != DefaultStudioTonemap)
			{
				value.TonemapType = value.Prism.tonemapType;
				value.HasPrism = true;
				value.Prism.tonemapType = DefaultStudioTonemap;
			}
			if (value.Prism.toneValues != DefaultStudioTone)
			{
				value.ToneValues = value.Prism.toneValues;
				value.HasPrism = true;
				value.Prism.toneValues = DefaultStudioTone;
			}
			if (!Mathf.Approximately(value.Prism.exposureUpperLimit, DefaultStudioExposureUpper))
			{
				value.ExposureUpperLimit = value.Prism.exposureUpperLimit;
				value.HasPrism = true;
				value.Prism.exposureUpperLimit = DefaultStudioExposureUpper;
			}
			if (value.Prism.useExposure != DefaultStudioUseExposure)
			{
				value.UseExposure = value.Prism.useExposure;
				value.HasPrism = true;
				value.Prism.useExposure = DefaultStudioUseExposure;
			}
		}
		if (value.RimLight != null && value.RimLight.color != DefaultStudioRimColor)
		{
			value.RimColor = value.RimLight.color;
			value.HasRimColor = true;
			value.RimLight.color = DefaultStudioRimColor;
		}
		if (value.MainLight != null && value.MainLight.shadows != LightShadows.None)
		{
			value.MainShadows = value.MainLight.shadows;
			value.HasMainShadows = true;
			value.MainLight.shadows = LightShadows.None;
		}
		if (value.HairLight != null && value.HairLight.shadows != LightShadows.None)
		{
			value.HairShadows = value.HairLight.shadows;
			value.HasHairShadows = true;
			value.HairLight.shadows = LightShadows.None;
		}
	}

	private static void RestoreStudio(Camera cam)
	{
		if (cam == null || !studioStates.TryGetValue(cam, out var value) || !value.Active)
		{
			return;
		}
		value.Active = false;
		cam.allowMSAA = value.AllowMSAA;
		cam.renderingPath = value.RenderingPath;
		if (value.StandaloneTexture != null && cam.targetTexture == value.StandaloneTexture && value.StandaloneAntialiasing > 1 && value.StandaloneTexture.antiAliasing != value.StandaloneAntialiasing)
		{
			value.StandaloneTexture.Release();
			value.StandaloneTexture.antiAliasing = value.StandaloneAntialiasing;
			value.StandaloneTexture.Create();
			cam.targetTexture = null;
			cam.targetTexture = value.StandaloneTexture;
		}
		value.StandaloneTexture = null;
		value.StandaloneAntialiasing = 0;
		if (value.HasInventoryStudioRig)
		{
			if (value.HasPrism && value.Prism != null)
			{
				value.Prism.tonemapType = value.TonemapType;
				value.Prism.toneValues = value.ToneValues;
				value.Prism.exposureUpperLimit = value.ExposureUpperLimit;
				value.Prism.useExposure = value.UseExposure;
			}
			if (value.HasRimColor && value.RimLight != null)
			{
				value.RimLight.color = value.RimColor;
			}
			if (value.HasMainShadows && value.MainLight != null)
			{
				value.MainLight.shadows = value.MainShadows;
			}
			if (value.HasHairShadows && value.HairLight != null)
			{
				value.HairLight.shadows = value.HairShadows;
			}
		}
	}

	internal static void RegisterCamera(Camera camera)
	{
		if (camera != null)
		{
			known.Add(camera);
		}
	}

	internal static bool IsCamera(Camera camera)
	{
		if (camera != null)
		{
			return known.Contains(camera);
		}
		return false;
	}

	internal static void UnregisterCamera(Camera camera)
	{
		if ((object)camera != null)
		{
			if (camera == null)
			{
				PruneDeadCameras();
				return;
			}
			DefaultPortraitFraming.CloseView(camera);
			Restore(camera);
			known.Remove(camera);
			views.Remove(camera);
			studioStates.Remove(camera);
		}
	}

	internal static void PruneDeadCameras()
	{
		DefaultPortraitFraming.PruneDead();
		EftSceneBridge.PruneDeadKeys(studioStates, delegate(StudioState s)
		{
			s.Active = false;
			s.StandaloneTexture = null;
		});
		EftSceneBridge.PruneDeadKeys(views, delegate(View v)
		{
			v.StopWindow(null);
			v.Pending = false;
		});
		known.RemoveWhere((Camera c) => c == null);
		if (firstCamera == null)
		{
			firstCamera = null;
		}
	}

	internal static void Register(CameraImage image)
	{
		if (image == null || image.targetCamera == null)
		{
			return;
		}
		Camera targetCamera = image.targetCamera;
		RegisterCamera(targetCamera);
		RenderTexture targetTexture = targetCamera.targetTexture;
		if (!(targetTexture == null))
		{
			if (!views.TryGetValue(targetCamera, out var value))
			{
				value = (views[targetCamera] = new View());
			}
			if (value.Texture != targetTexture)
			{
				value.StopWindow(targetCamera);
				value.Capture(image, targetTexture);
			}
			else if (value.Image != image)
			{
				value.Image = image;
				value.Raw = image.GetComponent<RawImage>();
			}
		}
	}

	internal static void Unregister(CameraImage image)
	{
		if (image != null)
		{
			UnregisterCamera(image.targetCamera);
		}
	}

	private static void Queue(View v, int w, int h, int aa, bool hi = false)
	{
		v.NextHi = hi;
		v.Pending = !v.Blocked && (v.Texture.width != w || v.Texture.height != h || v.Texture.antiAliasing != aa || v.HiRes != hi);
		if (v.Pending)
		{
			v.NextWidth = w;
			v.NextHeight = h;
			v.NextAA = aa;
			hasPending = true;
		}
	}

	internal static void CommitPending()
	{
		if (!hasPending)
		{
			return;
		}
		hasPending = false;
		foreach (KeyValuePair<Camera, View> view in views)
		{
			View value = view.Value;
			if (!value.Pending)
			{
				continue;
			}
			value.Pending = false;
			Camera key = view.Key;
			RenderTexture texture = value.Texture;
			if (!key || !value.Image || !value.Image.isActiveAndEnabled || !texture || key.targetTexture != texture || !value.Raw || value.Raw.texture != texture || RaidWorldReady.IsBattleRaid)
			{
				continue;
			}
			int width = texture.width;
			int height = texture.height;
			int antiAliasing = texture.antiAliasing;
			key.targetTexture = null;
			try
			{
				if (CreateSurface(value, value.NextWidth, value.NextHeight, value.NextAA, value.NextHi))
				{
					value.Changed = true;
					value.HiRes = value.NextHi;
				}
				else
				{
					value.Blocked = true;
					CreateSurface(value, width, height, antiAliasing, value.HiRes);
					Plugin.Log?.LogWarning("Keeping previous preview resolution on " + key.name);
				}
			}
			finally
			{
				key.targetTexture = texture;
				key.ResetAspect();
			}
		}
	}

	private static void DescribeSurface(View v, int width, int height, int samples, bool fourTimes)
	{
		RenderTexture texture = v.Texture;
		texture.width = width;
		texture.height = height;
		texture.antiAliasing = samples;
		texture.useMipMap = fourTimes || v.HasMips;
		texture.autoGenerateMips = fourTimes || v.AutoMips;
		texture.mipMapBias = (fourTimes ? (-1f) : v.MipBias);
	}

	private static bool CreateSurface(View v, int width, int height, int samples, bool fourTimes)
	{
		try
		{
			v.Texture.Release();
			DescribeSurface(v, width, height, samples, fourTimes);
			return v.Texture.Create();
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("Character preview allocation: " + ex.Message);
			return false;
		}
	}

	private static void MenuPreview(Camera cam, View v)
	{
		if (!v.Image || !v.Raw || v.Raw.texture != v.Texture || cam.orthographic || cam.usePhysicalProperties)
		{
			v.Pending = false;
			v.StopWindow(cam);
			return;
		}
		if (menuMaxEdge == 0)
		{
			v.StopWindow(cam);
			Queue(v, v.Width, v.Height, 1);
			return;
		}
		if (v.Window == null)
		{
			v.Window = new CameraWindow();
		}
		Rect uv;
		Vector2 vector = v.Window.Measure(v.Raw, out uv);
		if (vector.x < 16f || vector.y < 16f)
		{
			v.Pending = false;
			v.StopWindow(cam);
			return;
		}
		v.VisibleSize = new Vector2(vector.x / Mathf.Clamp(Mathf.Abs(uv.width), 0.0625f, 1f), vector.y / Mathf.Clamp(Mathf.Abs(uv.height), 0.0625f, 1f));
		Vector2Int vector2Int = PortraitSampling.Size(vector.x, vector.y, uv.width, uv.height, menuMaxEdge, SystemInfo.maxTextureSize, SystemInfo.graphicsMemorySize, MultiPreviewActive);
		RenderTexture texture = v.Texture;
		Queue(v, vector2Int.x, vector2Int.y, 1, (float)vector2Int.y > 3f * v.VisibleSize.y);
		if (texture.filterMode != FilterMode.Bilinear || texture.wrapMode != TextureWrapMode.Clamp)
		{
			texture.filterMode = FilterMode.Bilinear;
			texture.wrapMode = TextureWrapMode.Clamp;
			v.Changed = true;
		}
		v.Window.Present(cam, v.HiRes ? (texture.width / 2) : texture.width, v.HiRes ? (texture.height / 2) : texture.height);
	}

	internal static float Prepare(Camera cam, bool studio = true)
	{
		if (cam == null)
		{
			return 1f;
		}
		int frameCount = Time.frameCount;
		if (previewFrameStamp != frameCount)
		{
			previewCamerasLastFrame = ((previewFrameStamp == frameCount - 1) ? previewCamerasThisFrame : 0);
			previewCamerasThisFrame = 1;
			firstCamera = cam;
			previewFrameStamp = frameCount;
		}
		else if (firstCamera != cam || !studio || RaidWorldReady.IsBattleRaid)
		{
			previewCamerasThisFrame = 2;
		}
		if (!views.TryGetValue(cam, out var value) && cam.targetTexture != null && !cam.orthographic)
		{
			RenderTexture targetTexture = cam.targetTexture;
			CameraImage image = null;
			CameraImage[] array = UnityEngine.Object.FindObjectsByType<CameraImage>(FindObjectsSortMode.None);
			foreach (CameraImage cameraImage in array)
			{
				if (cameraImage != null && cameraImage.targetCamera == cam)
				{
					image = cameraImage;
					break;
				}
			}
			value = new View();
			value.Capture(image, targetTexture);
			views[cam] = value;
		}
		else if (value != null && cam.targetTexture != null && value.Texture != cam.targetTexture)
		{
			RenderTexture targetTexture2 = cam.targetTexture;
			value.StopWindow(cam);
			value.Capture(value.Image, targetTexture2);
		}
		bool flag = value != null && value.Texture != null && value.Texture == cam.targetTexture;
		if (studio)
		{
			ApplyStudio(cam, flag);
		}
		else
		{
			RestoreStudio(cam);
		}
		if (!flag)
		{
			return 1f;
		}
		if (studio && !RaidWorldReady.IsBattleRaid)
		{
			MenuPreview(cam, value);
		}
		else
		{
			value.Pending = false;
			value.StopWindow(cam);
			LivePreview(cam, value, studio);
		}
		float farClipPlane = cam.farClipPlane;
		float nearClipPlane = cam.nearClipPlane;
		float num = Mathf.Min(0.7f, farClipPlane * 0.1f);
		float num2 = (farClipPlane - num) / (farClipPlane - nearClipPlane);
		if (!cam.orthographic)
		{
			return num2 * nearClipPlane / num;
		}
		return num2;
	}

	private static void LivePreview(Camera cam, View v, bool studio)
	{
		float num = v.Width;
		float num2 = v.Height;
		float num3 = 1f;
		if (MaxEdge > 0)
		{
			bool flag = WardrobeUI.Current != null && WardrobeUI.Current.IsOpen;
			int maxEdge = MaxEdge;
			bool multiPreviewActive = MultiPreviewActive;
			int a = ((SystemInfo.maxTextureSize > 0) ? Mathf.Min(SystemInfo.maxTextureSize, 4096) : 4096);
			int b = (flag ? Mathf.Min(maxEdge, 1680) : (multiPreviewActive ? Mathf.Min(maxEdge, 2160) : Mathf.Min(maxEdge, 2560)));
			int num4 = Mathf.Min(a, b);
			num3 = Mathf.Min(1f, (float)num4 / (float)Mathf.Max(v.Width, v.Height));
			if (v.Image != null)
			{
				Vector2 vector = DisplayPixels(v.Image.GetComponent<RectTransform>());
				if (vector.x > 16f && vector.y > 16f)
				{
					RawImage component = v.Image.GetComponent<RawImage>();
					float a2 = (flag ? 0.55f : 0.35f);
					float num5 = (flag ? 1.25f : 1.5f);
					float num6 = ((component != null) ? Mathf.Max(a2, Mathf.Abs(component.uvRect.width)) : 1f);
					float num7 = ((component != null) ? Mathf.Max(a2, Mathf.Abs(component.uvRect.height)) : 1f);
					int num8 = Mathf.Max(1, Mathf.RoundToInt(vector.x / num6));
					int num9 = Mathf.Max(1, Mathf.RoundToInt(vector.y / num7));
					float num10 = (float)num8 * num5;
					float num11 = (float)num9 * num5;
					float a3 = Mathf.Min(1f, (float)num4 / Mathf.Max(num10, num11));
					float num12 = (flag ? 0.52f : (multiPreviewActive ? 0.75f : 0.6f)) * (float)num4 * (float)num4;
					float b2 = Mathf.Min(1f, Mathf.Sqrt(num12 / Mathf.Max(1f, num10 * num11)));
					num = num10;
					num2 = num11;
					num3 = Mathf.Min(a3, b2);
				}
			}
		}
		int num13 = Mathf.Max(1, Mathf.RoundToInt(num * num3));
		int num14 = Mathf.Max(1, Mathf.RoundToInt(num2 * num3));
		int num15 = ((studio && !cam.orthographic) ? 1 : v.Antialiasing);
		if (v.HiRes || v.Texture.width != num13 || v.Texture.height != num14 || v.Texture.antiAliasing != num15)
		{
			v.Changed = true;
			v.Texture.Release();
			DescribeSurface(v, num13, num14, num15, fourTimes: false);
			v.HiRes = false;
			v.Texture.filterMode = FilterMode.Bilinear;
			v.Texture.wrapMode = TextureWrapMode.Clamp;
			if (v.Texture.anisoLevel < 4)
			{
				v.Texture.anisoLevel = 4;
			}
			v.Texture.Create();
			cam.targetTexture = null;
			cam.targetTexture = v.Texture;
			cam.ResetAspect();
		}
		else if (v.Texture.filterMode != FilterMode.Bilinear)
		{
			v.Texture.filterMode = FilterMode.Bilinear;
			v.Texture.wrapMode = TextureWrapMode.Clamp;
		}
	}

	internal static void Restore(Camera cam)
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
		RestoreStudio(cam);
		if (!views.TryGetValue(cam, out var value))
		{
			return;
		}
		value.StopWindow(cam);
		value.Pending = false;
		if (!value.Changed || value.Texture == null || value.Texture != cam.targetTexture)
		{
			return;
		}
		value.Changed = false;
		value.Texture.filterMode = value.Filter;
		value.Texture.wrapMode = value.Wrap;
		value.Texture.anisoLevel = value.Aniso;
		if (value.HiRes || value.Texture.width != value.Width || value.Texture.height != value.Height || value.Texture.antiAliasing != value.Antialiasing)
		{
			if (!RaidWorldReady.IsBattleRaid && (bool)value.Image && Camera.current == cam)
			{
				Queue(value, value.Width, value.Height, value.Antialiasing);
				return;
			}
			cam.targetTexture = null;
			value.Texture.Release();
			DescribeSurface(value, value.Width, value.Height, value.Antialiasing, fourTimes: false);
			value.HiRes = false;
			cam.targetTexture = value.Texture;
			cam.ResetAspect();
		}
	}

	internal static void Reset()
	{
		foreach (Camera item in new List<Camera>(studioStates.Keys))
		{
			RestoreStudio(item);
		}
		foreach (Camera item2 in new List<Camera>(views.Keys))
		{
			Restore(item2);
		}
		studioStates.Clear();
		views.Clear();
		known.Clear();
		baselineResolved = false;
		hasPending = false;
		previewFrameStamp = -1;
		previewCamerasThisFrame = (previewCamerasLastFrame = 0);
		firstCamera = null;
	}
}
