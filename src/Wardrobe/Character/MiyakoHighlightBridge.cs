using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using EFT;
using EFT.CameraControl;
using Gfl2.Destroyer.Rendering;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer;

internal static class MiyakoHighlightBridge
{
	private struct HighlightEntry
	{
		public SkinnedMeshRenderer Renderer;

		public Material Material;

		public int SubmeshMask;
	}

	private const string PluginGuid = "top.himesamanoyume.miyakocarryservice";

	private static readonly int HighlightColorId = Shader.PropertyToID("_HighlightColor");

	private static readonly int HighlightWidthId = Shader.PropertyToID("_HighlightOutlinesWidth");

	private static FieldInfo commandBufferField;

	private static readonly Dictionary<int, Material> materialCache = new Dictionary<int, Material>(16);

	private static readonly Dictionary<int, int> submeshMaskCache = new Dictionary<int, int>(32);

	private static readonly List<HighlightEntry> pendingBatch = new List<HighlightEntry>(16);

	private static readonly Plane[] mainPlanes = new Plane[6];

	private static readonly Plane[] opticPlanes = new Plane[6];

	private static bool hasMainPlanes;

	private static bool hasOpticPlanes;

	private static Shader cachedShader;

	private static bool installed;

	internal static void Install(Harmony harmony)
	{
		if (installed || harmony == null || !Chainloader.PluginInfos.TryGetValue("top.himesamanoyume.miyakocarryservice", out var value) || value?.Instance == null)
		{
			return;
		}
		try
		{
			Type type = value.Instance.GetType().Assembly.GetType("MiyakoCarryService.Client.Mgrs.HighlightMgr", throwOnError: false);
			if (type == null)
			{
				return;
			}
			commandBufferField = AccessTools.Field(type, "_commandBuffer");
			MethodInfo methodInfo = AccessTools.Method(type, "SwitchShaders");
			MethodInfo methodInfo2 = AccessTools.Method(type, "BatchRenderers", new Type[3]
			{
				typeof(Player),
				typeof(Shader),
				typeof(Color)
			});
			MethodInfo methodInfo3 = AccessTools.Method(type, "ExecuteBatchRendering");
			MethodInfo methodInfo4 = AccessTools.Method(type, "Clear");
			if (!(commandBufferField == null) && !(methodInfo2 == null) && !(methodInfo3 == null))
			{
				if (methodInfo != null)
				{
					harmony.Patch(methodInfo, new HarmonyMethod(typeof(MiyakoHighlightBridge), "OnSwitchShadersPrefix"));
				}
				harmony.Patch(methodInfo2, null, new HarmonyMethod(typeof(MiyakoHighlightBridge), "OnBatchRenderersPostfix"));
				harmony.Patch(methodInfo3, null, new HarmonyMethod(typeof(MiyakoHighlightBridge), "OnExecuteBatchPostfix"));
				if (methodInfo4 != null)
				{
					harmony.Patch(methodInfo4, null, new HarmonyMethod(typeof(MiyakoHighlightBridge), "OnClearPostfix"));
				}
				installed = true;
				Plugin.Log?.LogInfo("Bound MiyakoCarryService teammate highlight bridge for GFL2 appearances.");
			}
		}
		catch (Exception ex)
		{
			Plugin.Log?.LogWarning("MiyakoCarryService highlight bridge unavailable: " + ex.GetBaseException().Message);
		}
	}

	internal static void Reset()
	{
		pendingBatch.Clear();
		submeshMaskCache.Clear();
		foreach (Material value in materialCache.Values)
		{
			if (value != null)
			{
				UnityEngine.Object.Destroy(value);
			}
		}
		materialCache.Clear();
		cachedShader = null;
	}

	private static void OnSwitchShadersPrefix()
	{
		pendingBatch.Clear();
		hasMainPlanes = false;
		hasOpticPlanes = false;
		if (!CameraManager.Exist)
		{
			return;
		}
		CameraManager instance = CameraManager.Instance;
		if (instance != null)
		{
			Camera camera = instance.Camera;
			if (camera != null && camera.isActiveAndEnabled)
			{
				GeometryUtility.CalculateFrustumPlanes(camera, mainPlanes);
				hasMainPlanes = true;
			}
			Camera camera2 = ((instance.OpticCameraManager != null) ? instance.OpticCameraManager.Camera : null);
			if (camera2 != null && camera2.isActiveAndEnabled)
			{
				GeometryUtility.CalculateFrustumPlanes(camera2, opticPlanes);
				hasOpticPlanes = true;
			}
		}
	}

	private static int ComputeSubmeshMask(SkinnedMeshRenderer r, Mesh mesh)
	{
		int instanceID = r.GetInstanceID();
		if (submeshMaskCache.TryGetValue(instanceID, out var value))
		{
			return value;
		}
		int num = Mathf.Min(30, mesh.subMeshCount);
		Material[] sharedMaterials = r.sharedMaterials;
		int num2 = 0;
		for (int i = 0; i < num; i++)
		{
			Material material = ((sharedMaterials != null && i < sharedMaterials.Length) ? sharedMaterials[i] : null);
			if (material != null)
			{
				string text = material.name ?? string.Empty;
				if (((material.shader != null) ? material.shader.name : string.Empty).IndexOf("EyeBlend", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("eyeblend", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("glint", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("ShadowProxy", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					continue;
				}
			}
			num2 |= 1 << i;
		}
		if (num2 == 0 && num > 0)
		{
			num2 = 1;
		}
		submeshMaskCache[instanceID] = num2;
		return num2;
	}

	private static void OnBatchRenderersPostfix(Player player, Shader shader, Color color)
	{
		DestroyerAppearance instance = DestroyerAppearance.Instance;
		if (instance == null || player == null || shader == null)
		{
			return;
		}
		PlayerBody playerBody = player.PlayerBody;
		if (playerBody == null || !instance.TryGetBodyRenderers(playerBody, out var renderers) || renderers == null || renderers.Count == 0)
		{
			return;
		}
		if ((object)cachedShader != shader)
		{
			Reset();
			cachedShader = shader;
		}
		int instanceID = playerBody.GetInstanceID();
		if (!materialCache.TryGetValue(instanceID, out var value) || value == null)
		{
			value = new Material(shader)
			{
				name = "Wardrobe Miyako Highlight"
			};
			materialCache[instanceID] = value;
		}
		value.SetColor(HighlightColorId, color);
		value.SetFloat(HighlightWidthId, 0.01f);
		for (int i = 0; i < renderers.Count; i++)
		{
			SkinnedMeshRenderer skinnedMeshRenderer = renderers[i];
			if (skinnedMeshRenderer == null || !skinnedMeshRenderer.enabled || skinnedMeshRenderer.forceRenderingOff || !skinnedMeshRenderer.gameObject.activeInHierarchy || skinnedMeshRenderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
			{
				continue;
			}
			Mesh sharedMesh = skinnedMeshRenderer.sharedMesh;
			if (!(sharedMesh == null))
			{
				Bounds bounds = skinnedMeshRenderer.bounds;
				if ((!hasMainPlanes && !hasOpticPlanes) || (hasMainPlanes && GeometryUtility.TestPlanesAABB(mainPlanes, bounds)) || (hasOpticPlanes && GeometryUtility.TestPlanesAABB(opticPlanes, bounds)))
				{
					pendingBatch.Add(new HighlightEntry
					{
						Renderer = skinnedMeshRenderer,
						Material = value,
						SubmeshMask = ComputeSubmeshMask(skinnedMeshRenderer, sharedMesh)
					});
				}
			}
		}
	}

	private static void OnExecuteBatchPostfix(object __instance)
	{
		if (pendingBatch.Count == 0 || __instance == null || commandBufferField == null)
		{
			return;
		}
		if (!(commandBufferField.GetValue(__instance) is CommandBuffer commandBuffer))
		{
			pendingBatch.Clear();
			return;
		}
		for (int i = 0; i < pendingBatch.Count; i++)
		{
			HighlightEntry highlightEntry = pendingBatch[i];
			if (highlightEntry.Renderer == null || highlightEntry.Material == null || highlightEntry.Renderer.sharedMesh == null)
			{
				continue;
			}
			int num = Mathf.Min(30, highlightEntry.Renderer.sharedMesh.subMeshCount);
			for (int j = 0; j < num; j++)
			{
				if ((highlightEntry.SubmeshMask & (1 << j)) != 0)
				{
					commandBuffer.DrawRenderer(highlightEntry.Renderer, highlightEntry.Material, j, -1);
				}
			}
		}
		pendingBatch.Clear();
	}

	private static void OnClearPostfix()
	{
		Reset();
	}
}
