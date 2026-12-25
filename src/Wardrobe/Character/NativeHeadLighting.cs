using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gfl2.Destroyer;

internal sealed class NativeHeadLighting : IDisposable
{
	private readonly List<KeyValuePair<Material, int>> materials = new List<KeyValuePair<Material, int>>();

	private readonly Shader shader;

	private readonly AssetBundle catalog;

	private readonly Light key;

	private readonly Light fill;

	private readonly Light rim;

	internal static int PreviewLayer = -1;

	internal static bool AppearanceVisible;

	internal static Camera TestCamera;

	internal static int TestKeySign = 1;

	private int lastCameraMode = -1;

	private Camera lastCheckedCam;

	private bool lastCheckedInventory;

	private bool lightsOn = true;

	public NativeHeadLighting(string path)
	{
		shader = Shader.Find("Standard");
		if (shader == null || !shader.isSupported)
		{
			catalog = AssetBundle.LoadFromFile(path);
			if (catalog != null)
			{
				shader = catalog.LoadAsset<Shader>("assets/local/destroyer-standard.shader");
			}
		}
		if (shader == null || !shader.isSupported)
		{
			throw new InvalidOperationException("EFT's opaque deferred Standard shader is unavailable.");
		}
		key = Make("Destroyer portrait key");
		fill = Make("Destroyer portrait fill");
		rim = Make("Destroyer portrait rim");
		Camera.onPreCull = (Camera.CameraCallback)Delegate.Combine(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
		Camera.onPostRender = (Camera.CameraCallback)Delegate.Combine(Camera.onPostRender, new Camera.CameraCallback(AfterCamera));
	}

	private static Light Make(string name)
	{
		GameObject gameObject = new GameObject(name);
		UnityEngine.Object.DontDestroyOnLoad(gameObject);
		gameObject.hideFlags = HideFlags.DontSave;
		Light light = gameObject.AddComponent<Light>();
		light.type = LightType.Directional;
		light.renderMode = LightRenderMode.ForcePixel;
		light.shadows = LightShadows.None;
		light.enabled = false;
		return light;
	}

	public Material Create(string name, Texture2D image, int role)
	{
		Material material = new Material(shader);
		material.name = "Destroyer " + name;
		material.SetOverrideTag("RenderType", "Opaque");
		material.renderQueue = 2000;
		material.SetFloat("_Mode", 0f);
		material.SetInt("_SrcBlend", 1);
		material.SetInt("_DstBlend", 0);
		material.SetInt("_ZWrite", 1);
		string[] array = new string[5] { "_ALPHATEST_ON", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON", "_METALLICGLOSSMAP", "_NORMALMAP" };
		foreach (string keyword in array)
		{
			material.DisableKeyword(keyword);
		}
		material.SetTexture("_MainTex", image);
		material.SetColor("_Color", Color.white);
		material.SetFloat("_Metallic", 0f);
		material.SetFloat("_Glossiness", role switch
		{
			2 => 0.59f,
			1 => 0.34f,
			_ => 0.24f,
		});
		if (role == 2)
		{
			material.SetFloat("_SpecularHighlights", 0f);
			material.SetFloat("_GlossyReflections", 0f);
			material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
			material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
		}
		material.SetTexture("_EmissionMap", image);
		material.EnableKeyword("_EMISSION");
		material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
		material.SetColor("_EmissionColor", Emission(role, raid: false));
		materials.Add(new KeyValuePair<Material, int>(material, role));
		return material;
	}

	private static Color Emission(int role, bool raid)
	{
		if (role == 3)
		{
			float num = (raid ? 0.008f : 0.032f);
			return new Color(num, num, num, 1f);
		}
		float num2 = (raid ? Mathf.Clamp(0.055f + 0.12f * RenderSettings.ambientLight.maxColorComponent, 0.05f, 0.19f) : (role switch
		{
			2 => 0.31f,
			1 => 0.28f,
			_ => 0.34f,
		}));
		return new Color(num2, num2 * ((role == 0) ? 0.99f : 1f), num2 * ((role == 1) ? 1.04f : 1f), 1f);
	}

	private static void SetLight(Light l, int layer, Vector3 from, Color colour, float strength)
	{
		l.gameObject.layer = layer;
		l.cullingMask = 1 << layer;
		l.color = colour;
		l.intensity = strength;
		l.transform.rotation = Quaternion.LookRotation(-from.normalized, Vector3.up);
		l.enabled = true;
	}

	private void BeforeCamera(Camera cam)
	{
		if (cam == null || cam.cameraType != CameraType.Game)
		{
			return;
		}
		if (!AppearanceVisible)
		{
			if (lightsOn)
			{
				Light light = key;
				Light light2 = fill;
				bool flag = (rim.enabled = false);
				bool enabled = (light2.enabled = flag);
				light.enabled = enabled;
				lightsOn = false;
			}
			return;
		}
		if ((object)cam != lastCheckedCam)
		{
			lastCheckedCam = cam;
			lastCheckedInventory = cam.name.IndexOf("inventory", StringComparison.OrdinalIgnoreCase) >= 0;
		}
		bool flag4 = lastCheckedInventory;
		bool flag5 = !(cam == TestCamera || flag4);
		int num = ((!flag5) ? ((!flag4) ? 1 : 2) : 0);
		if (lastCameraMode != num)
		{
			foreach (KeyValuePair<Material, int> material in materials)
			{
				if (material.Key != null)
				{
					int value = material.Value;
					float num2 = ((!flag4) ? 1f : (value switch
					{
						2 => 0.9f,
						1 => 0.83f,
						0 => 0.77f,
						_ => 0.9f,
					}));
					Color color = value switch
					{
						2 => new Color(1.04f, 0.99f, 0.85f, 1f),
						0 => new Color(1.04f, 0.96f, 0.945f, 1f),
						_ => Color.white,
					};
					material.Key.SetColor("_Color", new Color(num2 * color.r, num2 * color.g, num2 * color.b, 1f));
					material.Key.SetColor("_EmissionColor", Emission(value, flag5) * (flag4 ? 0.76f : 1f));
				}
			}
			lastCameraMode = num;
		}
		if (lightsOn)
		{
			Light light3 = key;
			Light light4 = fill;
			bool flag = (rim.enabled = false);
			bool enabled = (light4.enabled = flag);
			light3.enabled = enabled;
			lightsOn = false;
		}
		if (!flag5 && PreviewLayer >= 0 && (cam.cullingMask & (1 << PreviewLayer)) != 0)
		{
			Transform transform = cam.transform;
			float num3 = ((!(cam == TestCamera)) ? 1 : TestKeySign);
			float num4 = (flag4 ? 0.57f : 1f);
			SetLight(key, PreviewLayer, -transform.forward * 0.77f - transform.right * 0.73f * num3 + transform.up * 0.66f, new Color(1f, 0.94f, 0.88f), 0.91f * num4);
			SetLight(fill, PreviewLayer, -transform.forward * 0.79f + transform.right * 0.6f * num3 + transform.up * 0.19f, new Color(0.75f, 0.84f, 1f), 0.32f * num4);
			SetLight(rim, PreviewLayer, transform.forward * 0.62f + transform.right * 0.7f * num3 + transform.up * 0.52f, new Color(0.81f, 0.88f, 1f), 0.48f * num4);
			lightsOn = true;
		}
	}

	private void AfterCamera(Camera cam)
	{
		if (lightsOn && key != null)
		{
			key.enabled = false;
			fill.enabled = false;
			rim.enabled = false;
			lightsOn = false;
		}
	}

	public void Dispose()
	{
		Camera.onPreCull = (Camera.CameraCallback)Delegate.Remove(Camera.onPreCull, new Camera.CameraCallback(BeforeCamera));
		Camera.onPostRender = (Camera.CameraCallback)Delegate.Remove(Camera.onPostRender, new Camera.CameraCallback(AfterCamera));
		if (key != null)
		{
			UnityEngine.Object.Destroy(key.gameObject);
		}
		if (fill != null)
		{
			UnityEngine.Object.Destroy(fill.gameObject);
		}
		if (rim != null)
		{
			UnityEngine.Object.Destroy(rim.gameObject);
		}
		if (catalog != null)
		{
			catalog.Unload(unloadAllLoadedObjects: false);
		}
		materials.Clear();
	}
}
