using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using EFT;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer
{
    // Bridges MiyakoCarryService's HighlightMgr (which batches EFT's hidden BodySkins LODs
    // into a BeforeImageEffects CommandBuffer) onto active GFL2 SkinnedMeshRenderers across
    // all opaque/main submeshes for both MainCamera and OpticCamera.
    internal static class MiyakoHighlightBridge
    {
        private const string PluginGuid = "top.himesamanoyume.miyakocarryservice";
        private static readonly int HighlightColorId = Shader.PropertyToID("_HighlightColor");
        private static readonly int HighlightWidthId = Shader.PropertyToID("_HighlightOutlinesWidth");

        private struct HighlightEntry
        {
            public SkinnedMeshRenderer Renderer;
            public Material Material;
            public int SubmeshMask;
        }

        private static FieldInfo commandBufferField;
        private static readonly Dictionary<int, Material> materialCache = new Dictionary<int, Material>(16);
        private static readonly Dictionary<int, int> submeshMaskCache = new Dictionary<int, int>(32);
        private static readonly List<HighlightEntry> pendingBatch = new List<HighlightEntry>(16);
        private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> mainPlanes = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane> opticPlanes = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Plane>(6);
        private static bool hasMainPlanes, hasOpticPlanes;
        private static Shader cachedShader;
        private static bool installed;

        internal static void Install(Harmony harmony)
        {
            if (installed || harmony == null) return;
            if (!Chainloader.PluginInfos.TryGetValue(PluginGuid, out var info) || info?.Instance == null)
                return;

            try
            {
                Assembly asm = info.Instance.GetType().Assembly;
                Type mgrType = asm.GetType("MiyakoCarryService.Client.Mgrs.HighlightMgr", false);
                if (mgrType == null) return;

                commandBufferField = AccessTools.Field(mgrType, "_commandBuffer");
                MethodInfo switchMethod = AccessTools.Method(mgrType, "SwitchShaders");
                MethodInfo batchMethod = AccessTools.Method(mgrType, "BatchRenderers", new[] { typeof(Player), typeof(Shader), typeof(Color) });
                MethodInfo execMethod = AccessTools.Method(mgrType, "ExecuteBatchRendering");
                MethodInfo clearMethod = AccessTools.Method(mgrType, "Clear");

                if (commandBufferField == null || batchMethod == null || execMethod == null) return;

                if (switchMethod != null)
                    harmony.Patch(switchMethod, prefix: new HarmonyMethod(typeof(MiyakoHighlightBridge), nameof(OnSwitchShadersPrefix)));
                harmony.Patch(batchMethod, postfix: new HarmonyMethod(typeof(MiyakoHighlightBridge), nameof(OnBatchRenderersPostfix)));
                harmony.Patch(execMethod, postfix: new HarmonyMethod(typeof(MiyakoHighlightBridge), nameof(OnExecuteBatchPostfix)));
                if (clearMethod != null)
                    harmony.Patch(clearMethod, postfix: new HarmonyMethod(typeof(MiyakoHighlightBridge), nameof(OnClearPostfix)));

                installed = true;
                Rendering.Plugin.Log?.LogInfo("Bound MiyakoCarryService teammate highlight bridge for GFL2 appearances.");
            }
            catch (Exception e)
            {
                Rendering.Plugin.Log?.LogWarning("MiyakoCarryService highlight bridge unavailable: " + e.GetBaseException().Message);
            }
        }

        internal static void Reset()
        {
            pendingBatch.Clear();
            submeshMaskCache.Clear();
            foreach (var mat in materialCache.Values)
            {
                if (mat != null) Object.Destroy(mat);
            }
            materialCache.Clear();
            cachedShader = null;
        }

        private static void OnSwitchShadersPrefix()
        {
            pendingBatch.Clear();
            hasMainPlanes = false;
            hasOpticPlanes = false;
            if (!EFT.CameraControl.CameraManager.Exist) return;
            var mgr = EFT.CameraControl.CameraManager.Instance;
            if (mgr == null) return;
            Camera mainCam = mgr.Camera;
            if (mainCam != null && mainCam.isActiveAndEnabled)
            {
                GeometryUtility.CalculateFrustumPlanes(mainCam, mainPlanes);
                hasMainPlanes = true;
            }
            Camera opticCam = mgr.OpticCameraManager != null ? mgr.OpticCameraManager.Camera : null;
            if (opticCam != null && opticCam.isActiveAndEnabled)
            {
                GeometryUtility.CalculateFrustumPlanes(opticCam, opticPlanes);
                hasOpticPlanes = true;
            }
        }

        private static int ComputeSubmeshMask(SkinnedMeshRenderer r, Mesh mesh)
        {
            int meshId = r.GetInstanceID();
            if (submeshMaskCache.TryGetValue(meshId, out int cached))
                return cached;

            int count = Mathf.Min(30, mesh.subMeshCount);
            var mats = r.sharedMaterials;
            int mask = 0;
            for (int i = 0; i < count; i++)
            {
                Material m = mats != null && i < mats.Length ? mats[i] : null;
                if (m != null)
                {
                    string mName = m.name ?? string.Empty;
                    string sName = m.shader != null ? m.shader.name : string.Empty;
                    if (sName.IndexOf("EyeBlend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mName.IndexOf("eyeblend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mName.IndexOf("glint", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mName.IndexOf("ShadowProxy", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                }
                mask |= (1 << i);
            }
            if (mask == 0 && count > 0) mask = 1;
            submeshMaskCache[meshId] = mask;
            return mask;
        }

        private static void OnBatchRenderersPostfix(Player player, Shader shader, Color color)
        {
            var app = DestroyerAppearance.Instance;
            if (app == null || player == null || shader == null) return;
            var body = player.PlayerBody;
            if (body == null || !app.TryGetBodyRenderers(body, out var renderers) || renderers == null || renderers.Count == 0)
                return;

            if (!Gfl2Ref.Same(cachedShader, shader))
            {
                Reset();
                cachedShader = shader;
            }

            int playerKey = body.GetInstanceID();
            if (!materialCache.TryGetValue(playerKey, out var highlightMat) || highlightMat == null)
            {
                highlightMat = new Material(shader) { name = "Wardrobe Miyako Highlight" };
                materialCache[playerKey] = highlightMat;
            }
            highlightMat.SetColor(HighlightColorId, color);
            highlightMat.SetFloat(HighlightWidthId, 0.01f);

            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                if (r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
                var mesh = r.sharedMesh;
                if (mesh == null) continue;

                Bounds b = r.bounds;
                bool inFrustum = (!hasMainPlanes && !hasOpticPlanes) ||
                                 (hasMainPlanes && GeometryUtility.TestPlanesAABB(mainPlanes, b)) ||
                                 (hasOpticPlanes && GeometryUtility.TestPlanesAABB(opticPlanes, b));
                if (!inFrustum) continue;

                pendingBatch.Add(new HighlightEntry
                {
                    Renderer = r,
                    Material = highlightMat,
                    SubmeshMask = ComputeSubmeshMask(r, mesh)
                });
            }
        }

        private static void OnExecuteBatchPostfix(object __instance)
        {
            if (pendingBatch.Count == 0 || __instance == null || commandBufferField == null) return;
            var cb = Gfl2Cast.As<CommandBuffer>(commandBufferField.GetValue(__instance));
            if (cb == null)
            {
                pendingBatch.Clear();
                return;
            }

            for (int i = 0; i < pendingBatch.Count; i++)
            {
                var item = pendingBatch[i];
                if (item.Renderer == null || item.Material == null || item.Renderer.sharedMesh == null) continue;
                int subCount = Mathf.Min(30, item.Renderer.sharedMesh.subMeshCount);
                for (int sub = 0; sub < subCount; sub++)
                {
                    if ((item.SubmeshMask & (1 << sub)) != 0)
                        cb.DrawRenderer(item.Renderer, item.Material, sub, -1);
                }
            }
            pendingBatch.Clear();
        }

        private static void OnClearPostfix()
        {
            Reset();
        }
    }
}
