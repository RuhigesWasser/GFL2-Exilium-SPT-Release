using System;
using System.Collections.Generic;
using EFT.CameraControl;
using RenderStackStructure.AmbientLightStructure;
using RenderStackStructure.Core;
using RenderStackStructure.HbaoStructure;
using RenderStackStructure.ImageEffects.AutoexposureStructure;
using RenderStackStructure.ImageEffects.ColorCorrectionStructure;
using RenderStackStructure.ImageEffects.NightVisionStructure;
using RenderStackStructure.ImageEffects.PhotographicTonemapperStructure;
using RenderStackStructure.ImageEffects.TonemappingStructure;
using RenderStackStructure.PbrSkyStructure;
using RenderStackStructure.StaticSkyStructure;
using RenderStackStructure.ThermalVisionStructure;
using UnityEngine;
using UnityEngine.Rendering;
using RsRenderStack = RenderStackStructure.Core.RenderStack;

namespace Gfl2.Destroyer.Rendering
{
    /// <summary>
    /// SPT 5.0 (EFT 1.3.5.1+) bridge to RenderStackStructure (CameraManagerRs / HideoutRenderStackController).
    /// Legacy CameraManagerMono maps still use PrismEffects / global::AmbientLight / global::HBAO;
    /// reworked maps (Interchange, Hideout, etc.) run RenderStack instead.
    /// </summary>
    internal static class EftRenderStackBridge
    {
        private static RsRenderStack cachedStack;
        private static int lastFeatureScanFrame = -1000;
        private static RenderStackStructure.AmbientLightStructure.AmbientLight cachedAmbient;
        private static ISky cachedSky;
        private static Camera cachedCam;
        private static CameraRenderer cachedCamRenderer;
        private static AmbientLightRenderer cachedAmbientRenderer;
        private static ThermalVisionRenderer cachedThermalRenderer;
        private static NightVision cachedNightVision;
        private static Tonemapping cachedTonemapping;
        private static PhotographicTonemapper cachedPhotoTonemapper;
        private static int cachedCamFrame = -1;
        private static int lastCamFeatureScanFrame = -1000;

        private static readonly int ReflectionBottomShadeId = Shader.PropertyToID("_ReflectionBottomShade");
        private static readonly int GlobalReflectionProbeId = Shader.PropertyToID("_MyGlobalReflectionProbe");
        private static readonly int[] EftGlobalShIds =
        {
            Shader.PropertyToID("_SHAr"), Shader.PropertyToID("_SHAg"), Shader.PropertyToID("_SHAb"),
            Shader.PropertyToID("_SHBr"), Shader.PropertyToID("_SHBg"), Shader.PropertyToID("_SHBb"),
            Shader.PropertyToID("_SHC")
        };
        private static readonly int[] UnityGlobalShIds =
        {
            Shader.PropertyToID("unity_SHAr"), Shader.PropertyToID("unity_SHAg"), Shader.PropertyToID("unity_SHAb"),
            Shader.PropertyToID("unity_SHBr"), Shader.PropertyToID("unity_SHBg"), Shader.PropertyToID("unity_SHBb"),
            Shader.PropertyToID("unity_SHC")
        };
        internal static string LastSkyShSource { get; private set; } = "none";

        private static bool TryGetCandidateStack(int slot, Camera cam, out RsRenderStack stack)
        {
            stack = null;
            try
            {
                switch (slot)
                {
                    case 0:
                        if (CameraManager.Exist)
                        {
                            var mgr = CameraManager.Instance;
                            var rsMgr = mgr != null ? mgr.TryCast<CameraManagerRs>() : null;
                            if (rsMgr != null && rsMgr._renderStack != null)
                            {
                                stack = rsMgr._renderStack;
                                return true;
                            }
                        }
                        break;
                    case 1:
                        if (cam != null)
                        {
                            var rsb = cam.GetComponent<RenderStackBehavior>();
                            if (rsb != null && rsb._renderStack != null)
                            {
                                stack = rsb._renderStack;
                                return true;
                            }
                        }
                        break;
                    case 2:
                        if (RenderStackInstance.IsInitialized && RenderStackInstance.Instance != null)
                        {
                            stack = RenderStackInstance.Instance;
                            return true;
                        }
                        break;
                    case 3:
                        var hideoutRs = EFT.Hideout.HideoutRenderStackController.Instance;
                        if (hideoutRs != null && hideoutRs._renderStack != null)
                        {
                            stack = hideoutRs._renderStack;
                            return true;
                        }
                        break;
                }
            }
            catch { }
            return false;
        }

        internal static bool TryGetActiveRenderStack(out RsRenderStack stack)
        {
            if (cachedStack != null && cachedCam != null && cachedCamFrame == Time.frameCount)
            {
                stack = cachedStack;
                return true;
            }
            for (int slot = 0; slot < 4; slot++)
            {
                if (TryGetCandidateStack(slot, null, out stack))
                    return true;
            }
            stack = null;
            return false;
        }

        private static void EnsureFeaturesCached(RsRenderStack stack)
        {
            bool sameStack = WardrobeIl2CppCompat.SameNative(cachedStack, stack);
            if (sameStack && cachedAmbient != null && cachedSky != null)
                return;
            int frame = Time.frameCount;
            if (sameStack && frame - lastFeatureScanFrame < 30)
                return;

            if (!sameStack)
            {
                cachedStack = stack;
                cachedAmbient = null;
                cachedSky = null;
                cachedCam = null;
                cachedCamRenderer = null;
                cachedAmbientRenderer = null;
                cachedThermalRenderer = null;
                cachedNightVision = null;
                cachedTonemapping = null;
                cachedPhotoTonemapper = null;
                cachedCamFrame = -1;
                lastCamFeatureScanFrame = -1000;
            }

            if (stack == null) return;
            lastFeatureScanFrame = frame;
            try
            {
                var featureSet = stack._features;
                var list = featureSet != null ? featureSet._features : null;
                if (list == null) return;
                int count = list.Count;
                for (int i = 0; i < count; i++)
                {
                    var f = list[i];
                    if (f == null) continue;
                    try
                    {
                        if (cachedAmbient == null)
                        {
                            var amb = f.TryCast<RenderStackStructure.AmbientLightStructure.AmbientLight>();
                            if (amb != null) cachedAmbient = amb;
                        }
                        if (cachedSky == null)
                        {
                            var pbr = f.TryCast<PbrSky>();
                            if (pbr != null) { cachedSky = pbr.TryCast<ISky>(); continue; }
                            var stat = f.TryCast<StaticSky>();
                            if (stat != null) { cachedSky = stat.TryCast<ISky>(); continue; }
                            var sky = f.TryCast<ISky>();
                            if (sky != null) cachedSky = sky;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static CameraRenderer MatchCameraInStack(RsRenderStack stack, Camera cam)
        {
            if (stack == null || cam == null) return null;
            try
            {
                var direct = stack.FindRenderer(cam);
                if (direct != null && WardrobeIl2CppCompat.SameNative(direct.Camera, cam))
                    return direct;
            }
            catch { }
            try
            {
                var renderers = stack._renderers;
                if (renderers == null) return null;
                int count = renderers.Count;
                for (int i = 0; i < count; i++)
                {
                    var r = renderers[i];
                    if (r != null && WardrobeIl2CppCompat.SameNative(r.Camera, cam))
                        return r;
                }
            }
            catch { }
            return null;
        }

        internal static bool TryFindCameraRenderer(Camera cam, out CameraRenderer renderer)
        {
            renderer = null;
            if (cam == null) return false;

            if (WardrobeIl2CppCompat.SameNative(cachedCam, cam) && cachedCamRenderer != null && cachedCamFrame == Time.frameCount)
            {
                renderer = cachedCamRenderer;
                return true;
            }

            for (int slot = 0; slot < 4; slot++)
            {
                if (!TryGetCandidateStack(slot, cam, out var stack) || stack == null)
                    continue;
                var matched = MatchCameraInStack(stack, cam);
                if (matched != null)
                {
                    EnsureFeaturesCached(stack);
                    CacheCameraRenderer(cam, matched);
                    renderer = matched;
                    return true;
                }
            }
            // A second camera can fail to resolve in the same frame. Invalidate
            // the shortcut in TryGetActiveRenderStack as well as the SH lookup.
            cachedCamFrame = -1;
            return false;
        }

        private static void CacheCameraRenderer(Camera cam, CameraRenderer r)
        {
            bool changed = !WardrobeIl2CppCompat.SameNative(cachedCam, cam) || !WardrobeIl2CppCompat.SameNative(cachedCamRenderer, r);
            int frame = Time.frameCount;
            cachedCam = cam;
            cachedCamRenderer = r;
            cachedCamFrame = frame;
            bool allFound = cachedAmbientRenderer != null &&
                (cachedTonemapping != null || cachedPhotoTonemapper != null) &&
                cachedNightVision != null && cachedThermalRenderer != null;
            if (!changed && (allFound || frame - lastCamFeatureScanFrame < 30))
                return;

            lastCamFeatureScanFrame = frame;
            if (changed)
            {
                cachedAmbientRenderer = null;
                cachedThermalRenderer = null;
                cachedNightVision = null;
                cachedTonemapping = null;
                cachedPhotoTonemapper = null;
            }

            try
            {
                var featRends = r._renderers;
                if (featRends != null)
                {
                    int n = featRends.Count;
                    for (int i = 0; i < n; i++)
                    {
                        var fr = featRends[i];
                        if (fr == null) continue;
                        if (cachedAmbientRenderer == null)
                        {
                            var ar = fr.TryCast<AmbientLightRenderer>();
                            if (ar != null) { cachedAmbientRenderer = ar; continue; }
                        }
                        if (cachedThermalRenderer == null)
                        {
                            var tr = fr.TryCast<ThermalVisionRenderer>();
                            if (tr != null) cachedThermalRenderer = tr;
                        }
                    }
                }
            }
            catch { }

            try
            {
                var effects = r._imageEffects?._imageEffects;
                if (effects != null)
                {
                    int n = effects.Count;
                    for (int i = 0; i < n; i++)
                    {
                        var eff = effects[i];
                        if (eff == null) continue;
                        if (cachedTonemapping == null)
                        {
                            var tm = eff.TryCast<Tonemapping>();
                            if (tm != null) { cachedTonemapping = tm; continue; }
                        }
                        if (cachedPhotoTonemapper == null)
                        {
                            var pt = eff.TryCast<PhotographicTonemapper>();
                            if (pt != null) { cachedPhotoTonemapper = pt; continue; }
                        }
                        if (cachedNightVision == null)
                        {
                            var nv = eff.TryCast<NightVision>();
                            if (nv != null) cachedNightVision = nv;
                        }
                    }
                }
            }
            catch { }
        }

        private static bool TryReadShaderGlobalSH(int[] ids, out SphericalHarmonicsL2 sh)
        {
            sh = new SphericalHarmonicsL2();
            Vector4 shc = Shader.GetGlobalVector(ids[6]);
            float dcSum = 0f;
            for (int c = 0; c < 3; c++)
            {
                Vector4 a = Shader.GetGlobalVector(ids[c]);
                Vector4 b = Shader.GetGlobalVector(ids[c + 3]);
                float c6 = b.z / 3f;
                float c0 = a.w + c6;
                var shRows=new ProbeRows501(ref sh);
                shRows[c, 0] = c0;
                shRows[c, 1] = a.y;
                shRows[c, 2] = a.z;
                shRows[c, 3] = a.x;
                shRows[c, 4] = b.x;
                shRows[c, 5] = b.y;
                shRows[c, 6] = c6;
                shRows[c, 7] = b.w;
                shRows[c, 8] = c == 0 ? shc.x : (c == 1 ? shc.y : shc.z);
                dcSum += Mathf.Max(0f, c0);
            }
            return dcSum > 1e-5f;
        }

        internal static bool TryGetCameraHarmonics(Camera cam, out SphericalHarmonicsL2 sh)
        {
            sh = default;
            if (cam == null || cachedCamFrame != Time.frameCount || !WardrobeIl2CppCompat.SameNative(cachedCam, cam)) return false;
            try
            {
                var arAmb = cachedAmbientRenderer != null ? cachedAmbientRenderer._ambientLight : null;
                if (arAmb != null)
                {
                    sh = arAmb.Harmonics;
                    float dc=sh[0,0]+sh[1,0]+sh[2,0];
                    // Only a recorded pass can distinguish a dark sky from an
                    // uninitialized camera. Do not substitute another camera's sky.
                    if (!float.IsInfinity(dc) && (dc>1e-6f ||
                        (dc==0f && cachedAmbientRenderer._recorded && (BattleLighting.UseSourceLighting || BattleLighting.Match416))))
                    {
                        LastSkyShSource = "RS.AmbRend";
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        internal static bool TryGetSkyHarmonics(out SphericalHarmonicsL2 sh)
        {
            sh = default;
            if (TryGetActiveRenderStack(out var stack))
            {
                EnsureFeaturesCached(stack);
                try
                {
                    if (cachedAmbient != null)
                    {
                        sh = cachedAmbient.Harmonics;
                        if (sh[0, 0] + sh[1, 0] + sh[2, 0] > 1e-6f)
                        {
                            LastSkyShSource = "RS.Amb";
                            return true;
                        }
                    }
                    if (cachedSky != null)
                    {
                        sh = cachedSky.HarmonicsContainer.FullSH;
                        if (sh[0, 0] + sh[1, 0] + sh[2, 0] > 1e-6f)
                        {
                            LastSkyShSource = "RS.Sky";
                            return true;
                        }
                    }
                }
                catch { }
            }

            try
            {
                if (TryReadShaderGlobalSH(EftGlobalShIds, out sh))
                {
                    LastSkyShSource = "EftGlobalSH";
                    return true;
                }
                if (TryReadShaderGlobalSH(UnityGlobalShIds, out sh))
                {
                    LastSkyShSource = "UnityGlobalSH";
                    return true;
                }
            }
            catch { }

            LastSkyShSource = "none";
            return false;
        }

        internal static bool TryGetScreenAmbient(
            Camera cam,
            out Material hostMat,
            out MaterialPropertyBlock hostBlock,
            out Mesh quadMesh,
            out Shader fallbackShader,
            out bool recorded,
            out string statusReason)
        {
            hostMat = null;
            hostBlock = null;
            quadMesh = null;
            fallbackShader = null;
            recorded = false;
            statusReason = "RS:noCR";
            if (!TryFindCameraRenderer(cam, out _))
            {
                statusReason = TryGetActiveRenderStack(out _) ? "RS:noCR" : "RS:noStack";
                return false;
            }

            var ar = cachedAmbientRenderer;
            if (ar == null)
            {
                statusReason = "RS:noAmbRend";
                return false;
            }
            try
            {
                hostMat = ar._screenAmbientMaterial;
                hostBlock = ar._screenAmbientBlock;
                quadMesh = ar._quadMesh;
                fallbackShader = ar._ambientLight?.Profile?.Shader;
                recorded = ar._recorded;
                if (hostMat == null) { statusReason = "RS:noMat"; return false; }
                if (quadMesh == null) { statusReason = "RS:noQuad"; return false; }
                if (!recorded) { statusReason = "RS.AmbientLight(unrecorded)"; return false; }
                statusReason = "RS.AmbientLight(recorded)";
                return true;
            }
            catch
            {
                statusReason = "RS:exception";
                return false;
            }
        }

        internal static bool TryGetBottomShadeOffset(Texture cube, out float offset)
        {
            offset = 2f;
            if (cube == null || !TryGetActiveRenderStack(out var stack))
                return false;
            EnsureFeaturesCached(stack);
            if (cachedAmbient == null) return false;
            var globalCube = Shader.GetGlobalTexture(GlobalReflectionProbeId);
            if (!WardrobeIl2CppCompat.SameNative(globalCube, cube))
                return false;
            offset = Mathf.Clamp(Shader.GetGlobalFloat(ReflectionBottomShadeId), 0f, 2f);
            return true;
        }

        internal static bool TryGetWetnessReflectionGain(Texture cube, out float gain)
        {
            gain = 1f;
            if (cube == null || !TryGetActiveRenderStack(out var stack))
                return false;
            EnsureFeaturesCached(stack);
            if (cachedAmbient == null) return false;
            var globalCube = Shader.GetGlobalTexture(GlobalReflectionProbeId);
            if (!WardrobeIl2CppCompat.SameNative(globalCube, cube))
                return false;
            try
            {
                var ssr = cachedAmbient._screenSpaceReflections;
                if (ssr != null && ssr.IsEnabled)
                {
                    gain = 1f;
                    return true;
                }
                var wetCurve = cachedAmbient.Profile?.ReflectionWettingCurve;
                if (wetCurve == null)
                {
                    gain = 1f;
                    return true;
                }
                float wetting = 0f;
                var w = cachedAmbient._wetting;
                if (w != null && w.VolumeValue != null)
                {
                    var cur = w.VolumeValue.Current;
                    wetting = cur.Enabled ? cur.Intensity : 0f;
                }
                else
                {
                    wetting = EFT.Weather.WeatherController.Instance?.RainController?.Wetting ?? 0f;
                }
                gain = Mathf.Max(0f, cachedAmbient.ReflectionIntensity * wetCurve.Evaluate(wetting));
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryGetSunLight(out Light sun)
        {
            sun = null;
            if (!TryGetActiveRenderStack(out var stack))
                return false;
            EnsureFeaturesCached(stack);
            try
            {
                var s = cachedSky != null ? cachedSky.Sun : null;
                if (s != null && s.type == LightType.Directional && s.isActiveAndEnabled && s.intensity > 0f)
                {
                    sun = s;
                    return true;
                }
            }
            catch { }
            return false;
        }

        internal static bool HasActiveTonemap(Camera cam, out string description) =>
            ReadTonemap501(cam, true, out description);

        internal static bool HasActiveTonemap501(Camera cam) =>
            ReadTonemap501(cam, false, out _);

        private static bool ReadTonemap501(Camera cam, bool describe, out string description)
        {
            description = "none";
            if (!TryFindCameraRenderer(cam, out _))
                return false;
            try
            {
                if (cachedTonemapping != null && cachedTonemapping.IsEnabled)
                {
                    // Keep both live profile reads and the getter inside the original exception boundary.
                    if (cachedTonemapping._profile != null)
                    {
                        var mode = cachedTonemapping._profile.TonemapType;
                        if (describe) description = "RS.Tonemapping(" + mode.ToString() + ")";
                    }
                    else if (describe) description = "RS.Tonemapping(Active)";
                    return true;
                }
                if (cachedPhotoTonemapper != null && cachedPhotoTonemapper.IsEnabled)
                {
                    var mode = cachedPhotoTonemapper.Mode;
                    if (describe) description = "RS.PhotographicTonemapper(" + mode + ")";
                    return true;
                }
            }
            catch { }
            return false;
        }

        internal static bool TryGetVisionState(Camera cam, out bool thermalOn, out bool nightOn)
        {
            thermalOn = false;
            nightOn = false;
            if (!TryFindCameraRenderer(cam, out _))
                return false;
            try
            {
                if (cachedThermalRenderer != null && cachedThermalRenderer._isActive)
                    thermalOn = true;
                if (cachedNightVision != null && cachedNightVision.IsEnabled)
                    nightOn = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static string GetIl2CppTypeName(object obj)
        {
            if (!(obj is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase b) || b.Pointer == IntPtr.Zero) return null;
            IntPtr klass = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(b.Pointer);
            if (klass == IntPtr.Zero) return null;
            IntPtr namePtr = Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(klass);
            return namePtr != IntPtr.Zero ? System.Runtime.InteropServices.Marshal.PtrToStringAnsi(namePtr) : null;
        }

        internal static string DescribeCameraEffects(Camera cam)
        {
            if (!TryFindCameraRenderer(cam, out var cr) || cr == null)
                return "not-RenderStack";
            var parts = new List<string>(8);
            try
            {
                var effects = cr._imageEffects?._imageEffects;
                if (effects != null)
                {
                    for (int i = 0; i < effects.Count; i++)
                    {
                        var eff = effects[i];
                        if (eff == null) continue;
                        if (eff.IsEnabled)
                            parts.Add(GetIl2CppTypeName(eff) ?? "?");
                    }
                }
            }
            catch { }
            return parts.Count > 0 ? string.Join(",", parts) : "none";
        }

        internal static string DescribeHbaoState(Camera cam)
        {
            if (!TryFindCameraRenderer(cam, out var cr) || cr == null || cr._renderers == null)
                return "none";
            try
            {
                var rends = cr._renderers;
                for (int i = 0; i < rends.Count; i++)
                {
                    var h = rends[i]?.TryCast<HbaoRenderer>();
                    if (h != null)
                    {
                        bool en = false; float inten = -1f;
                        string inj = "?";
                        try
                        {
                            var f = h._feature;
                            if (f != null && f.VolumeValue != null) { en = f.VolumeValue.Current.Enabled; inten = f.VolumeValue.Current.Intensity; }
                            if (h._profile != null) inj = h._profile.InjectionPoint.ToString();
                        }
                        catch { }
                        var drt = h._downsampledRT;
                        return string.Format("en={0},was={1},int={2:F2},inj={3},rt={4}",
                            en, h._wasEnabled, inten, inj, drt != null ? drt.width + "x" + drt.height : "null");
                    }
                }
            }
            catch { }
            return "none";
        }

        internal static string DescribeCameraPipeline(Camera cam)
        {
            if (!TryFindCameraRenderer(cam, out var cr) || cr == null)
                return "not-RenderStack";
            try
            {
                string upscaler = GetIl2CppTypeName(cr._upscaler) ?? "none";
                string presenter = GetIl2CppTypeName(cr._presenter) ?? "none";
                string aa = GetIl2CppTypeName(cr._antialiasing) ?? "none";
                var outSz = cr._outputSize;
                return string.Format("up={0} pres={1} aa={2} out={3}x{4}", upscaler, presenter, aa, outSz.x, outSz.y);
            }
            catch
            {
                return "error";
            }
        }
    }
}
