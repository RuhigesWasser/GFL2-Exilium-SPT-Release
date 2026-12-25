using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer.Rendering;

[HarmonyPatch(typeof(AmbientLight), "SetSH")]
internal static class EftAmbientBridge
{
	private static AmbientLight activeInstance;

	private static RenderTexture activeReflectionCube;

	private static SphericalHarmonicsL2 activeSkySH;

	private static readonly int AoSixFinalId = Shader.PropertyToID("_AOSix_AOFinal");

	private static readonly int GBuffer0Id = Shader.PropertyToID("_CameraGBufferTexture0");

	private static readonly int GBuffer1Id = Shader.PropertyToID("_CameraGBufferTexture1");

	private static readonly int GBuffer2Id = Shader.PropertyToID("_CameraGBufferTexture2");

	private static readonly int ReflectionBottomShadeId = Shader.PropertyToID("_ReflectionBottomShade");

	private static readonly int[] GlobalShIds = new int[7]
	{
		Shader.PropertyToID("_SHAr"),
		Shader.PropertyToID("_SHAg"),
		Shader.PropertyToID("_SHAb"),
		Shader.PropertyToID("_SHBr"),
		Shader.PropertyToID("_SHBg"),
		Shader.PropertyToID("_SHBb"),
		Shader.PropertyToID("_SHC")
	};

	private static readonly FieldInfo ScreenAmbientMatField = AccessTools.Field(typeof(AmbientLight), "_screenAmbientMaterial");

	private static readonly FieldInfo ScreenAmbientBlockField = AccessTools.Field(typeof(AmbientLight), "_screenAmbientBlock");

	private static readonly FieldInfo FullscreenQuadField = AccessTools.Field(typeof(AmbientLight), "_quadMesh");

	private static readonly FieldInfo ManagedCamerasField = AccessTools.Field(typeof(AmbientLight), "_cameras");

	private static AmbientLight cachedAmbHost;

	private static Material cachedHostMat;

	private static MaterialPropertyBlock cachedHostBlock;

	private static IDictionary cachedManagedCams;

	private static Mesh cachedQuadMesh;

	private static int lastProxyCopiedFrame = -1;

	private static Material lastCopiedProxyMat;

	[HarmonyPostfix]
	private static void Postfix(AmbientLight __instance, RenderTexture ____cubeRT, SphericalHarmonicsL2 __0)
	{
		if ((object)activeInstance != __instance)
		{
			activeInstance = __instance;
			cachedAmbHost = null;
			cachedHostMat = null;
			cachedHostBlock = null;
			cachedManagedCams = null;
		}
		activeSkySH = __0;
		activeReflectionCube = ____cubeRT;
	}

	internal static bool TryGetSkyHarmonics(out SphericalHarmonicsL2 sh)
	{
		sh = activeSkySH;
		if (activeInstance != null)
		{
			return activeInstance.isActiveAndEnabled;
		}
		return false;
	}

	internal static float GetBottomShadeOffset(Texture cube)
	{
		if (activeInstance != null && activeInstance.isActiveAndEnabled && (object)activeReflectionCube == cube)
		{
			return Mathf.Clamp(Shader.GetGlobalFloat(ReflectionBottomShadeId), 0f, 2f);
		}
		return 2f;
	}

	internal static float GetWetnessReflectionGain(Texture cube)
	{
		if (activeInstance == null || !activeInstance.isActiveAndEnabled || (object)activeReflectionCube != cube || activeInstance.IsSSREnable)
		{
			return 1f;
		}
		AnimationCurve reflectionWettingFunc = activeInstance._reflectionWettingFunc;
		if (reflectionWettingFunc != null)
		{
			return Mathf.Max(0f, activeInstance.ReflectionIntensity * reflectionWettingFunc.Evaluate(RainController.Wetting));
		}
		return 1f;
	}

	internal static bool RecordScreenAmbient(CommandBuffer cb, Camera cam, ref Material proxyMat, Texture clearSpecTex, RenderTexture harmonizedNormals, bool flattenForFace = false, IReadOnlyList<Rect> scissorRects = null)
	{
		if (activeInstance == null || !activeInstance.isActiveAndEnabled || !activeInstance.IsCorrectLayer(cam.cullingMask))
		{
			return false;
		}
		if ((object)cachedAmbHost != activeInstance || cachedHostMat == null || cachedHostBlock == null)
		{
			cachedAmbHost = activeInstance;
			cachedManagedCams = ManagedCamerasField?.GetValue(activeInstance) as IDictionary;
			cachedHostMat = ScreenAmbientMatField?.GetValue(activeInstance) as Material;
			cachedHostBlock = ScreenAmbientBlockField?.GetValue(activeInstance) as MaterialPropertyBlock;
			if (cachedQuadMesh == null)
			{
				cachedQuadMesh = FullscreenQuadField?.GetValue(null) as Mesh;
			}
		}
		if (cachedManagedCams != null && !cachedManagedCams.Contains(cam))
		{
			return false;
		}
		Material material = cachedHostMat;
		MaterialPropertyBlock materialPropertyBlock = cachedHostBlock;
		Mesh mesh = cachedQuadMesh;
		if (material == null || materialPropertyBlock == null || mesh == null)
		{
			return false;
		}
		bool flag = material.shader != null && material.shader.name == "Hidden/AOSix/ScreenAmbient";
		Shader shader = ((flag && activeInstance.ScreenAmbientShader != null && activeInstance.ScreenAmbientShader.isSupported) ? activeInstance.ScreenAmbientShader : material.shader);
		if (shader == null)
		{
			return false;
		}
		bool flag2 = false;
		if (proxyMat == null || proxyMat.shader != shader)
		{
			if (proxyMat != null)
			{
				Object.Destroy(proxyMat);
			}
			proxyMat = new Material(shader);
			flag2 = true;
		}
		int frameCount = Time.frameCount;
		if (flag2 || lastProxyCopiedFrame != frameCount || (object)lastCopiedProxyMat != proxyMat)
		{
			proxyMat.CopyPropertiesFromMaterial(material);
			if (flag && shader == material.shader)
			{
				proxyMat.SetTexture(AoSixFinalId, Texture2D.whiteTexture);
			}
			proxyMat.SetTexture(GBuffer0Id, Texture2D.whiteTexture);
			proxyMat.SetTexture(GBuffer1Id, clearSpecTex);
			lastProxyCopiedFrame = frameCount;
			lastCopiedProxyMat = proxyMat;
		}
		proxyMat.SetTexture(GBuffer2Id, harmonizedNormals);
		cb.SetGlobalTexture(GBuffer0Id, Texture2D.whiteTexture);
		cb.SetGlobalTexture(GBuffer1Id, clearSpecTex);
		cb.SetGlobalTexture(GBuffer2Id, harmonizedNormals);
		if (flattenForFace)
		{
			Vector4 globalVector = Shader.GetGlobalVector(GlobalShIds[6]);
			float num = 0f;
			float num2 = 0f;
			float num3 = 0f;
			float num4 = 0f;
			float num5 = 0f;
			float num6 = 0f;
			for (int i = 0; i < 3; i++)
			{
				Vector4 globalVector2 = Shader.GetGlobalVector(GlobalShIds[i]);
				Vector4 globalVector3 = Shader.GetGlobalVector(GlobalShIds[i + 3]);
				float num7 = Mathf.Max(0f, globalVector2.w + globalVector3.z / 3f);
				float num8 = i switch
				{
					1 => globalVector.y,
					0 => globalVector.x,
					_ => globalVector.z,
				};
				float num9 = Mathf.Max(num7, globalVector2.y + globalVector2.w - num8);
				switch (i)
				{
				case 0:
					num = num7;
					num4 = num9;
					break;
				case 1:
					num2 = num7;
					num5 = num9;
					break;
				default:
					num3 = num7;
					num6 = num9;
					break;
				}
			}
			float num10 = num * 0.2126f + num2 * 0.7152f + num3 * 0.0722f;
			float num11 = num4 * 0.2126f + num5 * 0.7152f + num6 * 0.0722f;
			float num12 = ((num10 > 0.0001f) ? Mathf.Lerp(1f, Mathf.Clamp(num11 / num10, 1f, 1.3f), 0.16f) : 1f);
			// Retain some directional SH on the face so it follows the body at doorways.
            const float directional = 0.40f;
            for (int channel = 0; channel < 7; ++channel)
            {
                Vector4 flat = Vector4.zero;
                if (channel < 3) flat.w = (channel == 0 ? num : channel == 1 ? num2 : num3) * num12;
                else if (channel == 6) flat.w = 1f;
                cb.SetGlobalVector(GlobalShIds[channel], Vector4.Lerp(flat, Shader.GetGlobalVector(GlobalShIds[channel]), directional));
            }
		}
		if (scissorRects != null && scissorRects.Count > 0)
		{
			for (int j = 0; j < scissorRects.Count; j++)
			{
				cb.EnableScissorRect(scissorRects[j]);
				cb.DrawMesh(mesh, Matrix4x4.identity, proxyMat, 0, 0, materialPropertyBlock);
				cb.DisableScissorRect();
			}
		}
		else
		{
			cb.DrawMesh(mesh, Matrix4x4.identity, proxyMat, 0, 0, materialPropertyBlock);
		}
		if (flattenForFace)
		{
			for (int k = 0; k < GlobalShIds.Length; k++)
			{
				cb.SetGlobalVector(GlobalShIds[k], Shader.GetGlobalVector(GlobalShIds[k]));
			}
		}
		cb.SetGlobalTexture(GBuffer2Id, BuiltinRenderTextureType.GBuffer2);
		cb.SetGlobalTexture(GBuffer0Id, BuiltinRenderTextureType.GBuffer0);
		cb.SetGlobalTexture(GBuffer1Id, BuiltinRenderTextureType.GBuffer1);
		return true;
	}
}
