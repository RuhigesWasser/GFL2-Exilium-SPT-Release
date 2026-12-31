using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using System.Reflection;
using Tarkov.CharacterRendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Gfl2.Destroyer.Rendering
{
    internal static class Plugin
    {
        internal static ManualLogSource Log;
    }

    /// <summary>
    /// Clean-room EFT camera, directional solar shadow-mask, dynamic scene-light registry,
    /// and multi-lamp indoor SH overflow integrator for NativeLayer.
    /// </summary>
    internal static class EftSceneBridge
    {
        internal static bool EnemyCrowdLod = true;

        private static readonly Dictionary<Camera, RenderTexture> solarMasks = new Dictionary<Camera, RenderTexture>();
        private static CommandBuffer solarCopyBuffer;
        private static Light hookedSun;
        private static bool maskFormatResolved;
        private static RenderTextureFormat maskFormat;

        private static readonly Dictionary<int,Light> registeredLights = new Dictionary<int,Light>(512);
        private static Light[] lightSnapshot;
        private static float nextLightCleanup;
        private static readonly List<Light> incrementalScratch = new List<Light>(8);
        private static readonly List<KeyValuePair<int,Light>> globalOrDynamicLights = new List<KeyValuePair<int,Light>>(64);
        private static readonly List<Light> dynamicVertexLights = new List<Light>(32);
        private static readonly Dictionary<long, List<Light>> staticLightGrid = new Dictionary<long, List<Light>>(256);
        private static readonly Dictionary<long, List<Light>> staticVertexGrid = new Dictionary<long, List<Light>>(128);
        private static readonly List<Light> queryLightsScratch = new List<Light>(64);
        private static readonly HashSet<int> querySeenIds = new HashSet<int>();
        private const float LightCellSize = 16f;
        private const float InvLightCellSize = 1f / LightCellSize;
        private static GameWorld trackedWorld;
        private static float nextFullLightScanAt;
        private static Camera trackedLightCamera;
        private static float nextCameraLightScanAt;
        private static int lastCameraChildren=-1,lastCameraDescendants=-1;
        private static int lastCameraLightFrame = -1;
        private static bool pendingDelayedWorldLightScan;

        // Diagnostic snapshot only. The renderer reads the grid and live list.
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
        internal static Light ActiveShadowSun { get { return hookedSun; } }

        private static long LightCellKey(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }

        private static bool IsLikelyDynamicLight(Light l)
        {
            if (l == null) return false;
            if (l.type == LightType.Directional || l.range >= 32f) return true;
            // Short-range emitters parented to the view can cross grid cells with the camera.
            if (l.GetComponentInParent<Camera>(true) != null) return true;
            Transform root = l.transform.root;
            if (root == null) return false;
            return root.GetComponent<Player>() != null ||
                   root.GetComponent<EFT.NextObservedPlayer.ObservedPlayerView>() != null;
        }

        private static void InsertStaticLightToGrid(Dictionary<long, List<Light>> grid, Light l)
        {
            Vector3 p = l.transform.position;
            float r = l.range + 2.2f; // Pad by actor bounds radius so single-cell lookup is 100% exact!
            int minX = Mathf.FloorToInt((p.x - r) * InvLightCellSize);
            int maxX = Mathf.FloorToInt((p.x + r) * InvLightCellSize);
            int minZ = Mathf.FloorToInt((p.z - r) * InvLightCellSize);
            int maxZ = Mathf.FloorToInt((p.z + r) * InvLightCellSize);
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                for (int cx = minX; cx <= maxX; cx++)
                {
                    long key = LightCellKey(cx, cz);
                    if (!grid.TryGetValue(key, out var bucket))
                    {
                        bucket = new List<Light>(8);
                        grid[key] = bucket;
                    }
                    bucket.Add(l);
                }
            }
        }

        internal static IList<Light> QueryNearbySceneLights(Vector3 pos)
        {
            queryLightsScratch.Clear();
            for (int i = 0; i < globalOrDynamicLights.Count; i++)
            {
                var l = globalOrDynamicLights[i].Value;
                if (l != null) queryLightsScratch.Add(l);
            }
            int cx = Mathf.FloorToInt(pos.x * InvLightCellSize);
            int cz = Mathf.FloorToInt(pos.z * InvLightCellSize);
            if (staticLightGrid.TryGetValue(LightCellKey(cx, cz), out var cell))
            {
                for (int i = 0; i < cell.Count; i++)
                {
                    var l = cell[i];
                    if (l != null) queryLightsScratch.Add(l);
                }
            }
            return queryLightsScratch;
        }

        internal static bool IsRaidWorldCamera(Camera cam)
        {
            if (cam == null || !Singleton<GameWorld>.Instantiated || !CameraManager.Exist)
                return false;
            var mgr = CameraManager.Instance;
            if (mgr == null) return false;
            if (cam == mgr.Camera) return true;
            return mgr.OpticCameraManager != null && cam == mgr.OpticCameraManager.Camera;
        }

        internal static bool IsOpticCamera(Camera cam)
        {
            if (cam == null || !Singleton<GameWorld>.Instantiated || !CameraManager.Exist)
                return false;
            var mgr = CameraManager.Instance;
            return mgr?.OpticCameraManager != null && cam == mgr.OpticCameraManager.Camera;
        }

        internal static void SyncSolarShadowHook(Light desiredSun)
        {
            Light target = (desiredSun != null && desiredSun.isActiveAndEnabled && desiredSun.type == LightType.Directional)
                ? desiredSun
                : null;
            if (Gfl2Ref.Same(target, hookedSun))
                return;

            if (hookedSun != null && solarCopyBuffer != null)
                hookedSun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, solarCopyBuffer);

            hookedSun = target;
            if (hookedSun == null)
            {
                solarCopyBuffer?.Clear();
                return;
            }

            if (solarCopyBuffer == null)
                solarCopyBuffer = new CommandBuffer { name = "Destroyer Solar Shadow Mask Bridge" };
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
                return null;

            RenderTexture maskRt = EnsureCameraMaskTarget(cam);
            solarCopyBuffer.Clear();
            solarCopyBuffer.Blit(BuiltinRenderTextureType.CurrentActive, maskRt);
            return maskRt;
        }

        internal static void RecordSolarMaskDefaultClear(CommandBuffer prepassBuffer, RenderTexture maskRt)
        {
            if (prepassBuffer == null || maskRt == null) return;
            // Default G=-1 sentinel marks "AfterScreenspaceMask did not execute this frame".
            // Cleared directly on the GPU timeline before shadow resolve (zero CPU RenderTexture.active stall).
            prepassBuffer.SetRenderTarget(maskRt);
            prepassBuffer.ClearRenderTarget(false, true, new Color(1f, -1f, 0f, 1f));
        }

        internal static RenderTexture GetSolarShadowMask(Camera cam)
        {
            if (cam == null || hookedSun == null || hookedSun.shadows == LightShadows.None || QualitySettings.shadows == ShadowQuality.Disable)
                return null;
            return solarMasks.TryGetValue(cam, out var rt) && rt != null && rt.IsCreated() ? rt : null;
        }

        private static RenderTexture EnsureCameraMaskTarget(Camera cam)
        {
            if (!maskFormatResolved)
            {
                maskFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf)
                    ? RenderTextureFormat.RGHalf
                    : RenderTextureFormat.ARGBHalf;
                maskFormatResolved = true;
            }

            int w = cam.targetTexture != null ? cam.targetTexture.width : Mathf.Max(1, cam.scaledPixelWidth);
            int h = cam.targetTexture != null ? cam.targetTexture.height : Mathf.Max(1, cam.scaledPixelHeight);
            if (solarMasks.TryGetValue(cam, out var existing) && existing != null && existing.width == w && existing.height == h && existing.IsCreated())
                return existing;

            if (existing != null)
            {
                existing.Release();
                Object.Destroy(existing);
            }

            var created = new RenderTexture(w, h, 0, maskFormat, RenderTextureReadWrite.Linear)
            {
                name = "Destroyer Solar Mask " + cam.name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            created.Create();
            solarMasks[cam] = created;
            return created;
        }

        internal static void ReleaseCamera(Camera cam)
        {
            if (ReferenceEquals(cam, null)) return;
            if (cam == null)
            {
                PruneDeadCameras();
                return;
            }
            PortraitOcclusion.Release(cam);
            if (solarMasks.TryGetValue(cam, out var rt))
            {
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
                solarMasks.Remove(cam);
            }
        }

        internal static void PruneDeadCameras()
        {
            PortraitOcclusion.PruneDead();
            PruneDeadKeys(solarMasks, rt =>
            {
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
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
            foreach (var kv in solarMasks)
                if (kv.Value != null) { kv.Value.Release(); Object.Destroy(kv.Value); }
            solarMasks.Clear();
            PortraitOcclusion.Reset();
        }

        internal static void PruneDeadKeys<TKey, TValue>(Dictionary<TKey, TValue> map, Action<TValue> onRemove = null)
            where TKey : Object
        {
            if (map == null || map.Count == 0) return;
            List<KeyValuePair<TKey, TValue>> dead = null;
            foreach (var kv in map)
            {
                if (kv.Key == null)
                    (dead ?? (dead = new List<KeyValuePair<TKey, TValue>>(4))).Add(kv);
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++)
            {
                if (map.Remove(dead[i].Key))
                    onRemove?.Invoke(dead[i].Value);
            }
        }

        // The camera hierarchy can receive new lights long after scene initialization.
        // Reuse the incremental registry (including its baked-light filter and ID dedup).
        // Never scan the map again for these or add a light of our own.
        private static void RefreshCameraLights()
        {
            if (lastCameraLightFrame == Time.frameCount) return;
            lastCameraLightFrame = Time.frameCount;
            var cam = CameraManager.Exist ? CameraManager.Instance?.Camera : null;
            if (cam == null) { trackedLightCamera = null; return; }
            bool responsive=BattleLighting.Enabled && BattleLighting.ResponsiveLights;
            if(responsive && Time.unscaledTime>=nextLightCleanup)
            {
                nextLightCleanup=Time.unscaledTime+.5f;
                DropDestroyedLights();
            }
            var root=cam.transform;
            bool changed=responsive && (root.childCount!=lastCameraChildren || root.hierarchyCount!=lastCameraDescendants);
            if (cam == trackedLightCamera && !changed && Time.unscaledTime < nextCameraLightScanAt) return;
            trackedLightCamera = cam;
            lastCameraChildren=root.childCount;lastCameraDescendants=root.hierarchyCount;
            // Inspect only the current camera hierarchy. A new short-lived light can
            // disappear before the normal background refresh.
            nextCameraLightScanAt = Time.unscaledTime + 0.20f;
            RegisterDynamicLightsUnder(cam);
        }

        internal static void RefreshSceneLightRegistry()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            bool changedWorld = !Gfl2Ref.Same(world, trackedWorld);
            if (!changedWorld)
            {
                if (!pendingDelayedWorldLightScan || Time.unscaledTime < nextFullLightScanAt)
                {
                    if (world != null) RefreshCameraLights();
                    return;
                }
                pendingDelayedWorldLightScan = false;
            }
            else
            {
                trackedWorld = world;
                trackedLightCamera = null;
                lastCameraLightFrame = -1;
                // Do one catch-up scan 6s after world load for late-spawned lights, then stop full-scene scans!
                pendingDelayedWorldLightScan = world != null;
                nextFullLightScanAt = Time.unscaledTime + 6f;
            }

            var found = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            registeredLights.Clear();
            lightSnapshot = null;
            incrementalScratch.Clear();
            globalOrDynamicLights.Clear();
            dynamicVertexLights.Clear();
            staticLightGrid.Clear();
            staticVertexGrid.Clear();
            for (int i = 0; i < found.Length; i++) RegisterLight(found[i], false);
        }

        private static void RegisterLight(Light lamp, bool dynamicRoot)
        {
            if (!IsEligibleSceneLight(lamp)) return;
            int id = lamp.GetInstanceID();
            if (registeredLights.ContainsKey(id)) return;
            registeredLights.Add(id, lamp);
            lightSnapshot = null;
            bool movable = dynamicRoot || IsLikelyDynamicLight(lamp);
            if (movable) globalOrDynamicLights.Add(new KeyValuePair<int,Light>(id, lamp));
            else InsertStaticLightToGrid(staticLightGrid, lamp);
            if (lamp.renderMode != LightRenderMode.ForceVertex || lamp.type == LightType.Directional) return;
            if (movable) dynamicVertexLights.Add(lamp);
            else InsertStaticLightToGrid(staticVertexGrid, lamp);
        }

        // Keep disabled lamps in pools. Only a destroyed Unity object releases
        // its registration, including its ID captured while the reference was live.
        private static void DropDestroyedLights()
        {
            int write = 0;
            for (int i = 0; i < globalOrDynamicLights.Count; i++)
            {
                var item = globalOrDynamicLights[i];
                if (item.Value == null) { registeredLights.Remove(item.Key); continue; }
                if (write != i) globalOrDynamicLights[write] = item;
                write++;
            }
            if (write == globalOrDynamicLights.Count) return;
            globalOrDynamicLights.RemoveRange(write, globalOrDynamicLights.Count - write);
            dynamicVertexLights.RemoveAll(lamp => lamp == null);
            lightSnapshot = null;
        }

        internal static void RegisterDynamicLightsUnder(Component root)
        {
            if (root == null) return;
            incrementalScratch.Clear();
            root.GetComponentsInChildren(true, incrementalScratch);
            for (int i = 0; i < incrementalScratch.Count; i++)
                RegisterLight(incrementalScratch[i], true);
            incrementalScratch.Clear();
        }

        private static bool IsEligibleSceneLight(Light l)
        {
            if (l == null) return false;
            var t = l.type;
            if (t != LightType.Point && t != LightType.Spot && t != LightType.Directional)
                return false;
            var bo = l.bakingOutput;
            return !(bo.isBaked && bo.lightmapBakeType == LightmapBakeType.Baked);
        }

        /// <summary>
        /// Folds nearby ForceVertex indoor fill lights not already claimed by LocalLightSet's 4 analytical
        /// slots into directional spherical harmonics with soft-knee energy protection.
        /// </summary>
        internal static void AccumulateOverflowVertexFill(
            Vector3 samplePos,
            int receiverMask,
            LocalLightSet analyticalSet,
            float referenceWhite,
            ref SphericalHarmonicsL2 sh)
        {
            int cx = Mathf.FloorToInt(samplePos.x * InvLightCellSize);
            int cz = Mathf.FloorToInt(samplePos.z * InvLightCellSize);
            staticVertexGrid.TryGetValue(LightCellKey(cx, cz), out var cellLamps);
            int cellCount = cellLamps != null ? cellLamps.Count : 0;
            int dynCount = dynamicVertexLights.Count;
            if (cellCount == 0 && dynCount == 0) return;

            int s0 = analyticalSet != null && analyticalSet[0].Weight > 0.05f && analyticalSet[0].Source != null ? analyticalSet[0].Source.GetInstanceID() : 0;
            int s1 = analyticalSet != null && analyticalSet[1].Weight > 0.05f && analyticalSet[1].Source != null ? analyticalSet[1].Source.GetInstanceID() : 0;
            int s2 = analyticalSet != null && analyticalSet[2].Weight > 0.05f && analyticalSet[2].Source != null ? analyticalSet[2].Source.GetInstanceID() : 0;
            int s3 = analyticalSet != null && analyticalSet[3].Weight > 0.05f && analyticalSet[3].Source != null ? analyticalSet[3].Source.GetInstanceID() : 0;

            float totalAddedLuma = 0f;
            float maxBudget = Mathf.Max(0.02f, referenceWhite * 0.24f);
            int total = cellCount + dynCount;

            for (int i = 0; i < total; i++)
            {
                var l = i < cellCount ? cellLamps[i] : dynamicVertexLights[i - cellCount];
                if (l == null || !l.isActiveAndEnabled || l.intensity <= 0f || (l.cullingMask & receiverMask) == 0)
                    continue;

                int id = l.GetInstanceID();
                if (id == s0 || id == s1 || id == s2 || id == s3)
                    continue;

                Vector3 toLight = l.transform.position - samplePos;
                float distSq = toLight.sqrMagnitude;
                float rangeSq = Mathf.Max(0.0001f, l.range * l.range);
                if (distSq >= rangeSq || distSq < 1e-6f)
                    continue;

                float atten = LocalLightSet.Falloff(l, samplePos);
                if (atten <= 0.0005f)
                    continue;

                Color lin = l.color.linear * (l.intensity * atten);
                if (l.useColorTemperature && Gfl2Bool.LightsUseColorTemperature())
                    lin *= Mathf.CorrelatedColorTemperatureToRGB(l.colorTemperature);

                float luma = lin.r * 0.2126f + lin.g * 0.7152f + lin.b * 0.0722f;
                if (luma <= 0.0002f)
                    continue;

                float remain = maxBudget - totalAddedLuma;
                if (remain <= 0.0005f)
                    break;

                float compressed = (luma * remain) / (luma + remain);
                float scale = compressed / luma;
                totalAddedLuma += compressed;

                Vector3 dir = toLight * (1f / Mathf.Sqrt(distSq));
                sh.AddDirectionalLight(dir, lin * scale, 0.22f);
            }
        }

        internal static Transform FindSkeletonBone(SkinnedMeshRenderer r, string exactName)
        {
            if (r == null || string.IsNullOrEmpty(exactName)) return null;
            var bones = r.bones;
            if (bones != null)
            {
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] != null && bones[i].name == exactName)
                        return bones[i];
            }
            return null;
        }
    }

    /// <summary>
    /// Clean-room bridge to EFT's AmbientLight sky harmonics, indoor stencil-masked ScreenAmbient pass,
    /// and wet-surface reflection multiplier.
    /// </summary>
    [HarmonyPatch(typeof(AmbientLight), nameof(AmbientLight.SetSH))]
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
        private static readonly int[] GlobalShIds =
        {
            Shader.PropertyToID("_SHAr"), Shader.PropertyToID("_SHAg"), Shader.PropertyToID("_SHAb"),
            Shader.PropertyToID("_SHBr"), Shader.PropertyToID("_SHBg"), Shader.PropertyToID("_SHBb"),
            Shader.PropertyToID("_SHC")
        };


        private static AmbientLight cachedAmbHost;
        private static Material cachedHostMat;
        private static MaterialPropertyBlock cachedHostBlock;
        private static Il2CppSystem.Collections.Generic.Dictionary<Camera, AmbientLight.CamSettings> cachedManagedCams;
        private static Mesh cachedQuadMesh;
        private static int lastProxyCopiedFrame = -1;
        private static Material lastCopiedProxyMat;
        internal static string LastAmbientSource { get; private set; } = "none";
        internal static string LastAmbientShader { get; private set; } = "none";
        // Scratch for a single face draw. Never write CPU snapshots back to global
        // shader state: RenderStack can change it between recording and execution.
        private static readonly Vector4[] faceSh = new Vector4[7];
        internal static string LastReceiverSh { get; private set; } = "none";

        private static bool ReadFaceSh(Camera cam, bool renderStack)
        {
            if (renderStack && EftRenderStackBridge.TryGetCameraHarmonics(cam, out var sh)) {
                NativeLayer.PackSH(faceSh,sh,1f,0);
                if (HasIrradiance(faceSh)) {
                    LastReceiverSh = "RS.AmbRend";
                    return true;
                }
                // A recorded black probe belongs to this view. Never borrow
                // the previous camera's global probe to flatten it.
                if (BattleLighting.Match416) return false;
            }
            for (int i = 0; i < GlobalShIds.Length; i++)
                faceSh[i] = Shader.GetGlobalVector(GlobalShIds[i]);
            if (!HasIrradiance(faceSh)) return false;
            LastReceiverSh = "global";
            return true;
        }
        private static bool HasIrradiance(Vector4[] packed)
        {
            for (int i = 0; i < packed.Length; i++) {
                var v = packed[i];
                float sum = v.x + v.y + v.z + v.w;
                if (float.IsNaN(sum) || float.IsInfinity(sum)) return false;
            }
            float energy = 0f;
            for (int c = 0; c < 3; c++) {
                float dc = packed[c].w + packed[c+3].z / 3f;
                energy += Mathf.Max(0f,dc);
            }
            return energy > 1e-6f;
        }

        [HarmonyPostfix]
        private static void Postfix(AmbientLight __instance, SphericalHarmonicsL2 __0)
        {
            if (!WardrobeIl2CppCompat.SameNative(activeInstance, __instance))
            {
                activeInstance = __instance;
                cachedAmbHost = null;
                cachedHostMat = null;
                cachedHostBlock = null;
                cachedManagedCams = null;
            }
            activeSkySH = __0;
            activeReflectionCube = __instance != null ? __instance._cubeRT : null;
        }

        internal static bool TryGetSkyHarmonics(Camera cam, out SphericalHarmonicsL2 sh)
        {
            if (EftRenderStackBridge.TryGetCameraHarmonics(cam, out sh)) return true;
            sh = activeSkySH;
            if (activeInstance != null && activeInstance.isActiveAndEnabled)
                return true;
            return EftRenderStackBridge.TryGetSkyHarmonics(out sh);
        }

        internal static float GetBottomShadeOffset(Texture cube)
        {
            if (activeInstance != null && activeInstance.isActiveAndEnabled && WardrobeIl2CppCompat.SameNative(activeReflectionCube, cube))
                return Mathf.Clamp(Shader.GetGlobalFloat(ReflectionBottomShadeId), 0f, 2f);
            if (EftRenderStackBridge.TryGetBottomShadeOffset(cube, out float rsOffset))
                return rsOffset;
            return 2f;
        }

        internal static float GetWetnessReflectionGain(Texture cube)
        {
            if (activeInstance != null && activeInstance.isActiveAndEnabled && WardrobeIl2CppCompat.SameNative(activeReflectionCube, cube))
            {
                if (activeInstance.IsSSREnable) return 1f;
                var wetCurve = activeInstance._reflectionWettingFunc;
                float wetting = EFT.Weather.WeatherController.Instance?.RainController?.Wetting ?? 0f;
                return wetCurve == null ? 1f : Mathf.Max(0f, activeInstance.ReflectionIntensity * wetCurve.Evaluate(wetting));
            }
            if (EftRenderStackBridge.TryGetWetnessReflectionGain(cube, out float rsGain))
                return rsGain;
            return 1f;
        }

        internal static bool RecordScreenAmbient(
            CommandBuffer cb,
            Camera cam,
            ref Material proxyMat,
            Texture clearSpecTex,
            RenderTexture harmonizedNormals,
            bool flattenForFace = false,
            IReadOnlyList<Rect> scissorRects = null)
        {
            Material hostMat = null;
            MaterialPropertyBlock hostBlock = null;
            Mesh quadMesh = null;
            Shader fallbackShader = null;
            bool renderStack = false;
            LastReceiverSh = "none";

            bool useLegacy = activeInstance != null && activeInstance.isActiveAndEnabled && activeInstance.IsCorrectLayer(cam.cullingMask);
            // A legacy AmbientLight may still be alive during the camera handoff.
            if (useLegacy && EftRenderStackBridge.TryFindCameraRenderer(cam, out _)) useLegacy = false;
            if (useLegacy)
            {
                if (!WardrobeIl2CppCompat.SameNative(cachedAmbHost, activeInstance) || cachedHostMat == null || cachedHostBlock == null)
                {
                    cachedAmbHost = activeInstance;
                    cachedManagedCams = activeInstance._cameras;
                    cachedHostMat = activeInstance._screenAmbientMaterial;
                    cachedHostBlock = activeInstance._screenAmbientBlock;
                    if (cachedQuadMesh == null)
                        cachedQuadMesh = AmbientLight._quadMesh;
                }

                if (cachedManagedCams != null && !cachedManagedCams.ContainsKey(cam))
                    useLegacy = false;
                if (useLegacy)
                {
                    hostMat = cachedHostMat;
                    hostBlock = cachedHostBlock;
                    quadMesh = cachedQuadMesh;
                    fallbackShader = activeInstance.ScreenAmbientShader;
                    LastAmbientSource = "LegacyAmbientLight";
                }
            }

            if (hostMat == null || quadMesh == null)
            {
                if (!EftRenderStackBridge.TryGetScreenAmbient(cam, out hostMat, out hostBlock, out quadMesh, out fallbackShader, out _, out string rsReason))
                {
                    LastAmbientSource = rsReason;
                    LastAmbientShader = "none";
                    return false;
                }
                LastAmbientSource = rsReason;
                renderStack = true;
            }
            if (hostMat == null || quadMesh == null)
            {
                LastAmbientShader = "none";
                return false;
            }

            bool isAoSix = hostMat.shader != null && hostMat.shader.name == "Hidden/AOSix/ScreenAmbient";
            Shader targetShader = (isAoSix && fallbackShader != null && fallbackShader.isSupported)
                ? fallbackShader
                : hostMat.shader;
            if (targetShader == null)
                return false;
            LastAmbientShader = targetShader.name ?? "unnamed";
            // In a black sky the room stencil can still supply valid lighting.
            // Use the regular field for faces when there is no neutral SH reference.
            if (flattenForFace && !ReadFaceSh(cam, renderStack)) return false;

            bool createdProxy = false;
            if (proxyMat == null || proxyMat.shader != targetShader)
            {
                if (proxyMat != null) Object.Destroy(proxyMat);
                proxyMat = new Material(targetShader);
                createdProxy = true;
            }

            // Each camera owns its proxies. Keep the room stencil and host parameters.
            int curFrame = Time.frameCount;
            if (createdProxy || lastProxyCopiedFrame != curFrame || !Gfl2Ref.Same(lastCopiedProxyMat, proxyMat))
            {
                proxyMat.CopyPropertiesFromMaterial(hostMat);
                if (isAoSix && targetShader == hostMat.shader)
                    proxyMat.SetTexture(AoSixFinalId, Texture2D.whiteTexture);
                proxyMat.SetTexture(GBuffer0Id, Texture2D.whiteTexture);
                proxyMat.SetTexture(GBuffer1Id, clearSpecTex);
                lastProxyCopiedFrame = curFrame;
                lastCopiedProxyMat = proxyMat;
            }
            proxyMat.SetTexture(GBuffer2Id, harmonizedNormals);

            cb.SetGlobalTexture(GBuffer0Id, Texture2D.whiteTexture);
            cb.SetGlobalTexture(GBuffer1Id, clearSpecTex);
            cb.SetGlobalTexture(GBuffer2Id, harmonizedNormals);

            if (flattenForFace)
            {
                // Flatten face ambient using chromaticity-preserving DC irradiance instead of
                // channel-wise blending 46% cold-blue sky zenith (+Y), which previously made faces
                // noticeably paler and colder than the neck/chest skin below the collar seam.
                Vector4 shc = faceSh[6];
                float dcR = 0f, dcG = 0f, dcB = 0f;
                float zenR = 0f, zenG = 0f, zenB = 0f;
                for (int c = 0; c < 3; c++)
                {
                    Vector4 ar = faceSh[c], br = faceSh[c + 3];
                    float dc = Mathf.Max(0f, ar.w + br.z / 3f);
                    float cTerm = c == 0 ? shc.x : (c == 1 ? shc.y : shc.z);
                    float zen = Mathf.Max(dc, ar.y + ar.w - cTerm);
                    if (c == 0) { dcR = dc; zenR = zen; }
                    else if (c == 1) { dcG = dc; zenG = zen; }
                    else { dcB = dc; zenB = zen; }
                }
                float dcLum = dcR * 0.2126f + dcG * 0.7152f + dcB * 0.0722f;
                float zenLum = zenR * 0.2126f + zenG * 0.7152f + zenB * 0.0722f;
                float lift = dcLum > 1e-4f
                    ? Mathf.Lerp(1f, Mathf.Clamp(zenLum / dcLum, 1f, 1.30f), 0.16f)
                    : 1f;
                proxyMat.SetVector(GlobalShIds[0], new Vector4(0f, 0f, 0f, dcR * lift));
                proxyMat.SetVector(GlobalShIds[1], new Vector4(0f, 0f, 0f, dcG * lift));
                proxyMat.SetVector(GlobalShIds[2], new Vector4(0f, 0f, 0f, dcB * lift));
                for (int i = 3; i < 6; i++) proxyMat.SetVector(GlobalShIds[i], Vector4.zero);
                proxyMat.SetVector(GlobalShIds[6], new Vector4(0f, 0f, 0f, 1f));
            }

            bool canScissor = WardrobeIl2CppCompat.HasCbScissorRect && scissorRects != null && scissorRects.Count > 0;
            if (canScissor)
            {
                for (int si = 0; si < scissorRects.Count; si++)
                {
                    cb.EnableScissorRect(scissorRects[si]);
                    if (hostBlock != null)
                        cb.DrawMesh(quadMesh, Matrix4x4.identity, proxyMat, 0, 0, hostBlock);
                    else
                        cb.DrawMesh(quadMesh, Matrix4x4.identity, proxyMat, 0, 0);
                    cb.DisableScissorRect();
                }
            }
            else
            {
                if (hostBlock != null)
                    cb.DrawMesh(quadMesh, Matrix4x4.identity, proxyMat, 0, 0, hostBlock);
                else
                    cb.DrawMesh(quadMesh, Matrix4x4.identity, proxyMat, 0, 0);
            }


            cb.SetGlobalTexture(GBuffer2Id, BuiltinRenderTextureType.GBuffer2);
            cb.SetGlobalTexture(GBuffer0Id, BuiltinRenderTextureType.GBuffer0);
            cb.SetGlobalTexture(GBuffer1Id, BuiltinRenderTextureType.GBuffer1);
            return true;
        }
    }
}
