using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    // Unity 6000.5 IL2CPP ParticleSystem module compatibility layer for CharacterWardrobe Signature VFX.
    // Reuses the proven ICall binding table + zero-GC Camera.onPreCull ColorOverLifetime LUT driver
    // (EFT 5.0 omits ColorOverLifetimeModule::set_colorBlittable_Injected from il2cpp_resolve_icall).
    internal static class WardrobeParticleCompat
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetBoolFn(ref IntPtr self, [MarshalAs(UnmanagedType.I1)] bool value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetIntFn(ref IntPtr self, int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetFloatFn(ref IntPtr self, float value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetVec3Fn(ref IntPtr self, ref Vector3 value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetPtrFn(ref IntPtr self, IntPtr objPtr);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetCurveFn(ref IntPtr self, ref ParticleSystem.MinMaxCurveBlittable value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetGradFn(ref IntPtr self, ref ParticleSystem.MinMaxGradientBlittable value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetIntIntFn(ref IntPtr self, int a, int b);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetCustomCurveFn(ref IntPtr self, int stream, int component, ref ParticleSystem.MinMaxCurveBlittable value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetCustomGradFn(ref IntPtr self, int stream, ref ParticleSystem.MinMaxGradientBlittable value);

        private static bool _probed;
        private static int _resolvedCount, _totalCount;
        private static readonly List<string> _missing = new List<string>();

        // ShapeModule
        private static SetBoolFn _shapeEnabled, _shapeAlign, _shapeUseMeshColors;
        private static SetIntFn _shapeType, _shapeRadiusMode, _shapeArcMode, _shapeMeshType;
        private static SetFloatFn _shapeAngle, _shapeLength, _shapeRadiusThickness, _shapeRadius, _shapeRadiusSpread, _shapeArc, _shapeArcSpread, _shapeRandDir, _shapeRandPos, _shapeSphDir, _shapeNormalOffset;
        private static SetVec3Fn _shapePos, _shapeRot, _shapeScale, _shapeBoxThickness;
        private static SetCurveFn _shapeRadiusSpeed, _shapeArcSpeed;
        private static SetPtrFn _shapeMesh;

        // ColorOverLifetimeModule
        private static SetBoolFn _colEnabled;
        private static SetGradFn _colGrad;

        // SizeOverLifetimeModule
        private static SetBoolFn _sizeEnabled, _sizeSepAxes;
        private static SetCurveFn _sizeCurve, _sizeX, _sizeY, _sizeZ;

        // TextureSheetAnimationModule
        private static SetBoolFn _texEnabled;
        private static SetIntFn _texMode, _texNumX, _texNumY, _texAnim, _texRowMode, _texRowIndex, _texCycle, _texUvMask;
        private static SetCurveFn _texStartFrame, _texFrameOverTime;
        private static SetPtrFn _texAddSprite;

        // CustomDataModule
        private static SetBoolFn _cdEnabled;
        private static SetIntIntFn _cdSetMode, _cdSetVecCount;
        private static SetCustomCurveFn _cdSetVector;
        private static SetCustomGradFn _cdSetColor;

        // VelocityOverLifetimeModule
        private static SetBoolFn _velEnabled;
        private static SetIntFn _velSpace;
        private static SetCurveFn _velX, _velY, _velZ, _velOrbX, _velOrbY, _velOrbZ, _velOrbOffX, _velOrbOffY, _velOrbOffZ, _velRadial, _velSpdMod;

        // NoiseModule
        private static SetBoolFn _noiseEnabled, _noiseSepAxes, _noiseDamping, _noiseRemapEnabled;
        private static SetIntFn _noiseOctaveCount, _noiseQuality;
        private static SetFloatFn _noiseFreq, _noiseOctaveMul, _noiseOctaveScale;
        private static SetCurveFn _noiseStr, _noiseStrX, _noiseStrY, _noiseStrZ, _noiseScroll, _noiseRemap, _noisePosAmt, _noiseRotAmt, _noiseSizeAmt;

        // TrailModule
        private static SetBoolFn _trEnabled, _trWorldSpace, _trDieWithParticles, _trSizeAffectsWidth, _trSizeAffectsLifetime, _trInheritColor, _trGenLighting, _trSplitRibbons, _trAttachRibbons;
        private static SetIntFn _trMode, _trTexMode, _trRibbonCount;
        private static SetFloatFn _trRatio, _trMinVertDist, _trShadowBias;
        private static SetCurveFn _trLifetime, _trWidthOverTrail;
        private static SetGradFn _trColorOverLifetime, _trColorOverTrail;

        // ForceOverLifetimeModule
        private static SetBoolFn _forceEnabled, _forceRandomized;
        private static SetIntFn _forceSpace;
        private static SetCurveFn _forceX, _forceY, _forceZ;

        private static T Resolve<T>(string icall) where T : Delegate
        {
            _totalCount++;
            IntPtr ptr = IL2CPP.il2cpp_resolve_icall(icall);
            if (ptr == IntPtr.Zero)
            {
                _missing.Add(icall);
                return null;
            }
            _resolvedCount++;
            return Marshal.GetDelegateForFunctionPointer<T>(ptr);
        }

        private static void EnsureProbed()
        {
            if (_probed) return;
            _probed = true;

            const string sh = "UnityEngine.ParticleSystem/ShapeModule::";
            _shapeEnabled = Resolve<SetBoolFn>(sh + "set_enabled");
            _shapeType = Resolve<SetIntFn>(sh + "set_shapeType");
            _shapePos = Resolve<SetVec3Fn>(sh + "set_position_Injected");
            _shapeRot = Resolve<SetVec3Fn>(sh + "set_rotation_Injected");
            _shapeScale = Resolve<SetVec3Fn>(sh + "set_scale_Injected");
            _shapeBoxThickness = Resolve<SetVec3Fn>(sh + "set_boxThickness_Injected");
            _shapeAngle = Resolve<SetFloatFn>(sh + "set_angle");
            _shapeLength = Resolve<SetFloatFn>(sh + "set_length");
            _shapeRadiusThickness = Resolve<SetFloatFn>(sh + "set_radiusThickness");
            _shapeRadius = Resolve<SetFloatFn>(sh + "set_radius");
            _shapeRadiusMode = Resolve<SetIntFn>(sh + "set_radiusMode");
            _shapeRadiusSpread = Resolve<SetFloatFn>(sh + "set_radiusSpread");
            _shapeRadiusSpeed = Resolve<SetCurveFn>(sh + "set_radiusSpeedBlittable_Injected");
            _shapeArc = Resolve<SetFloatFn>(sh + "set_arc");
            _shapeArcMode = Resolve<SetIntFn>(sh + "set_arcMode");
            _shapeArcSpread = Resolve<SetFloatFn>(sh + "set_arcSpread");
            _shapeArcSpeed = Resolve<SetCurveFn>(sh + "set_arcSpeedBlittable_Injected");
            _shapeRandDir = Resolve<SetFloatFn>(sh + "set_randomDirectionAmount");
            _shapeRandPos = Resolve<SetFloatFn>(sh + "set_randomPositionAmount");
            _shapeSphDir = Resolve<SetFloatFn>(sh + "set_sphericalDirectionAmount");
            _shapeAlign = Resolve<SetBoolFn>(sh + "set_alignToDirection");
            _shapeMeshType = Resolve<SetIntFn>(sh + "set_meshShapeType");
            _shapeNormalOffset = Resolve<SetFloatFn>(sh + "set_normalOffset");
            _shapeUseMeshColors = Resolve<SetBoolFn>(sh + "set_useMeshColors");
            _shapeMesh = Resolve<SetPtrFn>(sh + "set_mesh_Injected");

            const string col = "UnityEngine.ParticleSystem/ColorOverLifetimeModule::";
            _colEnabled = Resolve<SetBoolFn>(col + "set_enabled");
            _colGrad = Resolve<SetGradFn>(col + "set_colorBlittable_Injected");

            const string sz = "UnityEngine.ParticleSystem/SizeOverLifetimeModule::";
            _sizeEnabled = Resolve<SetBoolFn>(sz + "set_enabled");
            _sizeSepAxes = Resolve<SetBoolFn>(sz + "set_separateAxes");
            _sizeCurve = Resolve<SetCurveFn>(sz + "set_sizeBlittable_Injected");
            _sizeX = Resolve<SetCurveFn>(sz + "set_xBlittable_Injected");
            _sizeY = Resolve<SetCurveFn>(sz + "set_yBlittable_Injected");
            _sizeZ = Resolve<SetCurveFn>(sz + "set_zBlittable_Injected");

            const string tx = "UnityEngine.ParticleSystem/TextureSheetAnimationModule::";
            _texEnabled = Resolve<SetBoolFn>(tx + "set_enabled");
            _texMode = Resolve<SetIntFn>(tx + "set_mode");
            _texNumX = Resolve<SetIntFn>(tx + "set_numTilesX");
            _texNumY = Resolve<SetIntFn>(tx + "set_numTilesY");
            _texAnim = Resolve<SetIntFn>(tx + "set_animation");
            _texRowMode = Resolve<SetIntFn>(tx + "set_rowMode");
            _texRowIndex = Resolve<SetIntFn>(tx + "set_rowIndex");
            _texCycle = Resolve<SetIntFn>(tx + "set_cycleCount");
            _texStartFrame = Resolve<SetCurveFn>(tx + "set_startFrameBlittable_Injected");
            _texFrameOverTime = Resolve<SetCurveFn>(tx + "set_frameOverTimeBlittable_Injected");
            _texUvMask = Resolve<SetIntFn>(tx + "set_uvChannelMask");
            _texAddSprite = Resolve<SetPtrFn>(tx + "AddSprite_Injected");

            const string cd = "UnityEngine.ParticleSystem/CustomDataModule::";
            _cdEnabled = Resolve<SetBoolFn>(cd + "set_enabled");
            _cdSetMode = Resolve<SetIntIntFn>(cd + "SetMode");
            _cdSetVecCount = Resolve<SetIntIntFn>(cd + "SetVectorComponentCount");
            _cdSetVector = Resolve<SetCustomCurveFn>(cd + "SetVectorInternal_Injected");
            _cdSetColor = Resolve<SetCustomGradFn>(cd + "SetColorInternal_Injected");

            const string vl = "UnityEngine.ParticleSystem/VelocityOverLifetimeModule::";
            _velEnabled = Resolve<SetBoolFn>(vl + "set_enabled");
            _velSpace = Resolve<SetIntFn>(vl + "set_space");
            _velX = Resolve<SetCurveFn>(vl + "set_xBlittable_Injected");
            _velY = Resolve<SetCurveFn>(vl + "set_yBlittable_Injected");
            _velZ = Resolve<SetCurveFn>(vl + "set_zBlittable_Injected");
            _velOrbX = Resolve<SetCurveFn>(vl + "set_orbitalXBlittable_Injected");
            _velOrbY = Resolve<SetCurveFn>(vl + "set_orbitalYBlittable_Injected");
            _velOrbZ = Resolve<SetCurveFn>(vl + "set_orbitalZBlittable_Injected");
            _velOrbOffX = Resolve<SetCurveFn>(vl + "set_orbitalOffsetXBlittable_Injected");
            _velOrbOffY = Resolve<SetCurveFn>(vl + "set_orbitalOffsetYBlittable_Injected");
            _velOrbOffZ = Resolve<SetCurveFn>(vl + "set_orbitalOffsetZBlittable_Injected");
            _velRadial = Resolve<SetCurveFn>(vl + "set_radialBlittable_Injected");
            _velSpdMod = Resolve<SetCurveFn>(vl + "set_speedModifierBlittable_Injected");

            const string ns = "UnityEngine.ParticleSystem/NoiseModule::";
            _noiseEnabled = Resolve<SetBoolFn>(ns + "set_enabled");
            _noiseSepAxes = Resolve<SetBoolFn>(ns + "set_separateAxes");
            _noiseStr = Resolve<SetCurveFn>(ns + "set_strengthBlittable_Injected");
            _noiseStrX = Resolve<SetCurveFn>(ns + "set_strengthXBlittable_Injected");
            _noiseStrY = Resolve<SetCurveFn>(ns + "set_strengthYBlittable_Injected");
            _noiseStrZ = Resolve<SetCurveFn>(ns + "set_strengthZBlittable_Injected");
            _noiseFreq = Resolve<SetFloatFn>(ns + "set_frequency");
            _noiseDamping = Resolve<SetBoolFn>(ns + "set_damping");
            _noiseOctaveCount = Resolve<SetIntFn>(ns + "set_octaveCount");
            _noiseOctaveMul = Resolve<SetFloatFn>(ns + "set_octaveMultiplier");
            _noiseOctaveScale = Resolve<SetFloatFn>(ns + "set_octaveScale");
            _noiseQuality = Resolve<SetIntFn>(ns + "set_quality");
            _noiseScroll = Resolve<SetCurveFn>(ns + "set_scrollSpeedBlittable_Injected");
            _noiseRemapEnabled = Resolve<SetBoolFn>(ns + "set_remapEnabled");
            _noiseRemap = Resolve<SetCurveFn>(ns + "set_remapBlittable_Injected");
            _noisePosAmt = Resolve<SetCurveFn>(ns + "set_positionAmountBlittable_Injected");
            _noiseRotAmt = Resolve<SetCurveFn>(ns + "set_rotationAmountBlittable_Injected");
            _noiseSizeAmt = Resolve<SetCurveFn>(ns + "set_sizeAmountBlittable_Injected");

            const string tr = "UnityEngine.ParticleSystem/TrailModule::";
            _trEnabled = Resolve<SetBoolFn>(tr + "set_enabled");
            _trMode = Resolve<SetIntFn>(tr + "set_mode");
            _trRatio = Resolve<SetFloatFn>(tr + "set_ratio");
            _trLifetime = Resolve<SetCurveFn>(tr + "set_lifetimeBlittable_Injected");
            _trMinVertDist = Resolve<SetFloatFn>(tr + "set_minVertexDistance");
            _trTexMode = Resolve<SetIntFn>(tr + "set_textureMode");
            _trRibbonCount = Resolve<SetIntFn>(tr + "set_ribbonCount");
            _trShadowBias = Resolve<SetFloatFn>(tr + "set_shadowBias");
            _trWorldSpace = Resolve<SetBoolFn>(tr + "set_worldSpace");
            _trDieWithParticles = Resolve<SetBoolFn>(tr + "set_dieWithParticles");
            _trSizeAffectsWidth = Resolve<SetBoolFn>(tr + "set_sizeAffectsWidth");
            _trSizeAffectsLifetime = Resolve<SetBoolFn>(tr + "set_sizeAffectsLifetime");
            _trInheritColor = Resolve<SetBoolFn>(tr + "set_inheritParticleColor");
            _trGenLighting = Resolve<SetBoolFn>(tr + "set_generateLightingData");
            _trSplitRibbons = Resolve<SetBoolFn>(tr + "set_splitSubEmitterRibbons");
            _trAttachRibbons = Resolve<SetBoolFn>(tr + "set_attachRibbonsToTransform");
            _trColorOverLifetime = Resolve<SetGradFn>(tr + "set_colorOverLifetimeBlittable_Injected");
            _trColorOverTrail = Resolve<SetGradFn>(tr + "set_colorOverTrailBlittable_Injected");
            _trWidthOverTrail = Resolve<SetCurveFn>(tr + "set_widthOverTrailBlittable_Injected");

            const string fc = "UnityEngine.ParticleSystem/ForceOverLifetimeModule::";
            _forceEnabled = Resolve<SetBoolFn>(fc + "set_enabled");
            _forceSpace = Resolve<SetIntFn>(fc + "set_space");
            _forceX = Resolve<SetCurveFn>(fc + "set_xBlittable_Injected");
            _forceY = Resolve<SetCurveFn>(fc + "set_yBlittable_Injected");
            _forceZ = Resolve<SetCurveFn>(fc + "set_zBlittable_Injected");
            _forceRandomized = Resolve<SetBoolFn>(fc + "set_randomized");

            Rendering.Plugin.Log?.LogInfo(
                $"[Wardrobe] ParticleSystem ICall compat resolved {_resolvedCount}/{_totalCount}" +
                $" (ColorOverLifetime={(_colGrad == null ? "pre-cull LUT" : "native")}, TexSprites={(_texMode != null && _texAddSprite != null ? "AVAILABLE" : "unregistered")}).");
            if (_missing.Count > 0)
                Rendering.Plugin.Log?.LogInfo($"[Wardrobe] Unregistered ParticleSystem ICalls ({_missing.Count}): {string.Join(", ", _missing)}");
        }

        // Zero-GC Camera.onPreCull ColorOverLifetime LUT driver (runs after ParticleSystemEndUpdateAll)
        private const int LutSize = 128;
        private sealed class ColEntry
        {
            public ParticleSystem Ps;
            public Color[] Lut;
            public Color[] LutMax;
            public ParticleSystemGradientMode ColMode;
            public Color BaseMin, BaseMax;
            public bool TwoColors;
            public Color[] BaseGradLut;
        }
        private static readonly List<ColEntry> _colEntries = new List<ColEntry>(32);
        private static Il2CppStructArray<ParticleSystem.Particle> _sharedBuf;
        private static Camera.CameraCallback _preCullCb;
        private static int _lastFrame = -1;

        private static Color[] BakeLut(ParticleSystem.MinMaxGradient mmg, out Color[] lutMax)
        {
            lutMax = null;
            if (mmg == null) return null;
            var lut = new Color[LutSize];
            const float inv = 1f / (LutSize - 1);
            switch (mmg.mode)
            {
                case ParticleSystemGradientMode.Color:
                    Color c = mmg.color;
                    for (int i = 0; i < LutSize; i++) lut[i] = c;
                    return lut;
                case ParticleSystemGradientMode.TwoColors:
                    Color cMin = mmg.colorMin;
                    Color cMax = mmg.colorMax;
                    lutMax = new Color[LutSize];
                    for (int i = 0; i < LutSize; i++) { lut[i] = cMin; lutMax[i] = cMax; }
                    return lut;
                case ParticleSystemGradientMode.Gradient:
                case ParticleSystemGradientMode.RandomColor:
                    var g = mmg.gradient;
                    if (g == null) return null;
                    for (int i = 0; i < LutSize; i++) lut[i] = g.Evaluate(i * inv);
                    return lut;
                case ParticleSystemGradientMode.TwoGradients:
                    var gMin = mmg.gradientMin;
                    var gMax = mmg.gradientMax ?? gMin;
                    if (gMax == null) return null;
                    if (gMin != null)
                    {
                        lutMax = new Color[LutSize];
                        for (int i = 0; i < LutSize; i++)
                        {
                            float t = i * inv;
                            lut[i] = gMin.Evaluate(t);
                            lutMax[i] = gMax.Evaluate(t);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < LutSize; i++) lut[i] = gMax.Evaluate(i * inv);
                    }
                    return lut;
            }
            return null;
        }

        // Use the authored value passed to the setter. On SPT 5.0 the interop getter
        // wraps native gradient pointers as IL2CPP objects. Evaluating those wrappers
        // can crash UnityPlayer before a managed exception can be raised.
        private static void CaptureStartColor(ParticleSystem.MinMaxGradient startColor, ColEntry entry)
        {
            entry.BaseMin = entry.BaseMax = Color.white;
            entry.TwoColors = false;
            entry.BaseGradLut = null;
            if (startColor == null) return;
            switch (startColor.mode)
            {
                case ParticleSystemGradientMode.Color:
                    entry.BaseMin = entry.BaseMax = startColor.color;
                    break;
                case ParticleSystemGradientMode.TwoColors:
                    entry.BaseMin = startColor.colorMin;
                    entry.BaseMax = startColor.colorMax;
                    entry.TwoColors = true;
                    break;
                case ParticleSystemGradientMode.Gradient:
                case ParticleSystemGradientMode.RandomColor:
                case ParticleSystemGradientMode.TwoGradients:
                    entry.BaseGradLut = BakeLut(startColor, out _);
                    break;
            }
        }

        private static float SeedHash01(uint seed)
        {
            seed ^= seed >> 16; seed *= 0x7feb352du;
            seed ^= seed >> 15; seed *= 0x846ca68bu;
            seed ^= seed >> 16;
            return (seed & 0xFFFFu) * (1f / 65535f);
        }

        private static void OnPreCull(Camera cam)
        {
            if (SignatureStage.IsStudioCamera(cam)) return;
            int frame = Time.frameCount;
            if (frame == _lastFrame) return;
            _lastFrame = frame;
            for (int i = _colEntries.Count - 1; i >= 0; i--)
            {
                var e = _colEntries[i];
                var ps = e.Ps;
                if (!ps) { _colEntries.RemoveAt(i); continue; }
                if (!ps.gameObject.activeInHierarchy) continue;
                int count = ps.particleCount;
                if (count <= 0) continue;
                if (count > 2048) count = 2048;
                if (_sharedBuf == null || _sharedBuf.Length < count)
                {
                    int cap = 128;
                    while (cap < count) cap <<= 1;
                    _sharedBuf = new Il2CppStructArray<ParticleSystem.Particle>(cap);
                }
                int got = ps.GetParticles(_sharedBuf, count);
                if (got <= 0) continue;
                var lut = e.Lut;
                var lutMax = e.LutMax;
                var colMode = e.ColMode;
                var bgLut = e.BaseGradLut;
                bool two = e.TwoColors;
                Color bMin = e.BaseMin, bMax = e.BaseMax;
                for (int k = 0; k < got; k++)
                {
                    var p = _sharedBuf[k];
                    Color g;
                    if (colMode == ParticleSystemGradientMode.RandomColor)
                    {
                        int ri = (int)(SeedHash01(p.m_RandomSeed ^ 0x9E3779B9u) * (LutSize - 1) + 0.5f);
                        if (ri < 0) ri = 0; else if (ri >= LutSize) ri = LutSize - 1;
                        g = lut[ri];
                    }
                    else
                    {
                        float sl = p.m_StartLifetime;
                        float age01 = sl > 1e-5f ? 1f - (p.m_Lifetime / sl) : 0f;
                        int idx = (int)(age01 * (LutSize - 1) + 0.5f);
                        if (idx < 0) idx = 0; else if (idx >= LutSize) idx = LutSize - 1;
                        g = lut[idx];
                        if (lutMax != null)
                        {
                            float cf = SeedHash01(p.m_RandomSeed ^ 0x9E3779B9u);
                            Color g2 = lutMax[idx];
                            g = new Color(
                                g.r + (g2.r - g.r) * cf,
                                g.g + (g2.g - g.g) * cf,
                                g.b + (g2.b - g.b) * cf,
                                g.a + (g2.a - g.a) * cf);
                        }
                    }
                    float br, bg, bb, ba;
                    if (bgLut != null)
                    {
                        int gi = (int)(SeedHash01(p.m_RandomSeed) * (LutSize - 1) + 0.5f);
                        if (gi < 0) gi = 0; else if (gi >= LutSize) gi = LutSize - 1;
                        Color bc = bgLut[gi];
                        br = bc.r; bg = bc.g; bb = bc.b; ba = bc.a;
                    }
                    else if (two)
                    {
                        float f = SeedHash01(p.m_RandomSeed);
                        br = bMin.r + (bMax.r - bMin.r) * f;
                        bg = bMin.g + (bMax.g - bMin.g) * f;
                        bb = bMin.b + (bMax.b - bMin.b) * f;
                        ba = bMin.a + (bMax.a - bMin.a) * f;
                    }
                    else { br = bMin.r; bg = bMin.g; bb = bMin.b; ba = bMin.a; }
                    int r = (int)(br * g.r * 255f + 0.5f);
                    int gr = (int)(bg * g.g * 255f + 0.5f);
                    int b = (int)(bb * g.b * 255f + 0.5f);
                    int a = (int)(ba * g.a * 255f + 0.5f);
                    p.m_StartColor = new Color32(
                        (byte)(r < 0 ? 0 : (r > 255 ? 255 : r)),
                        (byte)(gr < 0 ? 0 : (gr > 255 ? 255 : gr)),
                        (byte)(b < 0 ? 0 : (b > 255 ? 255 : b)),
                        (byte)(a < 0 ? 0 : (a > 255 ? 255 : a)));
                    _sharedBuf[k] = p;
                }
                ps.SetParticles(_sharedBuf, got);
            }
        }

        private static void InvokeCurve(SetCurveFn fn, ref IntPtr p, ParticleSystem.MinMaxCurve c)
        {
            if (fn == null || c == null) return;
            ParticleSystem.MinMaxCurveBlittable b = c;
            fn(ref p, ref b);
        }

        private static void InvokeGrad(SetGradFn fn, ref IntPtr p, ParticleSystem.MinMaxGradient g)
        {
            if (fn == null || g == null) return;
            ParticleSystem.MinMaxGradientBlittable b = g;
            fn(ref p, ref b);
        }

        internal static void SetBurstsSafe(ParticleSystem.EmissionModule emission, ParticleSystem.Burst[] bursts)
        {
            if (bursts == null || bursts.Length == 0) return;
            emission.burstCount = bursts.Length;
            for (int i = 0; i < bursts.Length; i++)
                emission.SetBurst(i, bursts[i]);
        }

        internal static void ConfigureShape(
            ParticleSystem ps, bool enabled, ParticleSystemShapeType type = ParticleSystemShapeType.Cone,
            Vector3 pos = default, Vector3 rot = default, Vector3 scale = default, Vector3 boxThickness = default,
            float angle = 25f, float length = 1f, float radiusThickness = 1f, float radius = 1f,
            ParticleSystemShapeMultiModeValue radiusMode = ParticleSystemShapeMultiModeValue.Random,
            float radiusSpread = 0f, ParticleSystem.MinMaxCurve radiusSpeed = null,
            float arc = 360f, ParticleSystemShapeMultiModeValue arcMode = ParticleSystemShapeMultiModeValue.Random,
            float arcSpread = 0f, ParticleSystem.MinMaxCurve arcSpeed = null,
            float randDir = 0f, float randPos = 0f, float sphDir = 0f, bool alignToDir = false,
            Mesh mesh = null, ParticleSystemMeshShapeType meshType = ParticleSystemMeshShapeType.Vertex,
            float normalOffset = 0f, bool useMeshColors = true)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _shapeEnabled?.Invoke(ref p, enabled);
            if (!enabled) return;
            _shapeType?.Invoke(ref p, (int)type);
            _shapePos?.Invoke(ref p, ref pos);
            _shapeRot?.Invoke(ref p, ref rot);
            if (scale != Vector3.zero) _shapeScale?.Invoke(ref p, ref scale);
            _shapeBoxThickness?.Invoke(ref p, ref boxThickness);
            _shapeAngle?.Invoke(ref p, angle);
            _shapeLength?.Invoke(ref p, length);
            _shapeRadiusThickness?.Invoke(ref p, radiusThickness);
            _shapeRadius?.Invoke(ref p, radius);
            _shapeRadiusMode?.Invoke(ref p, (int)radiusMode);
            _shapeRadiusSpread?.Invoke(ref p, radiusSpread);
            InvokeCurve(_shapeRadiusSpeed, ref p, radiusSpeed);
            _shapeArc?.Invoke(ref p, arc);
            _shapeArcMode?.Invoke(ref p, (int)arcMode);
            _shapeArcSpread?.Invoke(ref p, arcSpread);
            InvokeCurve(_shapeArcSpeed, ref p, arcSpeed);
            _shapeRandDir?.Invoke(ref p, randDir);
            _shapeRandPos?.Invoke(ref p, randPos);
            _shapeSphDir?.Invoke(ref p, sphDir);
            _shapeAlign?.Invoke(ref p, alignToDir);
            if (mesh != null)
            {
                _shapeMeshType?.Invoke(ref p, (int)meshType);
                _shapeNormalOffset?.Invoke(ref p, normalOffset);
                _shapeUseMeshColors?.Invoke(ref p, useMeshColors);
                _shapeMesh?.Invoke(ref p, UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(mesh));
            }
        }

        internal static void ConfigureColorOverLifetime(ParticleSystem ps,
            ParticleSystem.MinMaxGradient startColor, ParticleSystem.MinMaxGradient gradient)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            if (gradient == null)
            {
                _colEnabled?.Invoke(ref p, false);
                return;
            }
            if (_colGrad != null)
            {
                _colEnabled?.Invoke(ref p, true);
                InvokeGrad(_colGrad, ref p, gradient);
                return;
            }
            _colEnabled?.Invoke(ref p, false);
            var lut = BakeLut(gradient, out var lutMax);
            if (lut == null) return;
            IntPtr targetPtr = ps.Pointer;
            ColEntry entry = null;
            for (int i = _colEntries.Count - 1; i >= 0; i--)
            {
                var e = _colEntries[i];
                if (!e.Ps) { _colEntries.RemoveAt(i); continue; }
                if (e.Ps.Pointer == targetPtr) { entry = e; break; }
            }
            if (entry == null) { entry = new ColEntry { Ps = ps }; _colEntries.Add(entry); }
            entry.Lut = lut;
            entry.LutMax = lutMax;
            entry.ColMode = gradient.mode;
            CaptureStartColor(startColor, entry);
            if (_preCullCb == null)
            {
                _preCullCb = (Camera.CameraCallback)OnPreCull;
                Camera.onPreCull += _preCullCb;
            }
        }

        internal static void ConfigureSizeOverLifetime(ParticleSystem ps, bool enabled, bool separateAxes,
            ParticleSystem.MinMaxCurve sizeOrX, ParticleSystem.MinMaxCurve y = null, ParticleSystem.MinMaxCurve z = null)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _sizeEnabled?.Invoke(ref p, enabled);
            if (!enabled) return;
            _sizeSepAxes?.Invoke(ref p, separateAxes);
            if (separateAxes)
            {
                InvokeCurve(_sizeX, ref p, sizeOrX);
                InvokeCurve(_sizeY, ref p, y);
                InvokeCurve(_sizeZ, ref p, z);
            }
            else InvokeCurve(_sizeCurve, ref p, sizeOrX);
        }

        internal static void ConfigureTextureSheet(ParticleSystem ps, bool enabled, int tilesX, int tilesY,
            ParticleSystemAnimationType anim, ParticleSystemAnimationRowMode rowMode, int rowIndex,
            int cycleCount, ParticleSystem.MinMaxCurve startFrame, ParticleSystem.MinMaxCurve frameOverTime,
            UVChannelFlags uvMask)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _texEnabled?.Invoke(ref p, enabled);
            if (!enabled) return;
            _texMode?.Invoke(ref p, (int)ParticleSystemAnimationMode.Grid);
            _texNumX?.Invoke(ref p, tilesX);
            _texNumY?.Invoke(ref p, tilesY);
            _texAnim?.Invoke(ref p, (int)anim);
            _texRowMode?.Invoke(ref p, (int)rowMode);
            _texRowIndex?.Invoke(ref p, rowIndex);
            _texCycle?.Invoke(ref p, cycleCount);
            InvokeCurve(_texStartFrame, ref p, startFrame);
            InvokeCurve(_texFrameOverTime, ref p, frameOverTime);
            _texUvMask?.Invoke(ref p, (int)uvMask);
        }

        internal static void EnableCustomData(ParticleSystem ps)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _cdEnabled?.Invoke(ref p, true);
        }

        internal static void SetCustomDataVector(ParticleSystem ps, int stream, int count, ParticleSystem.MinMaxCurve[] curves)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _cdSetMode?.Invoke(ref p, stream, (int)ParticleSystemCustomDataMode.Vector);
            _cdSetVecCount?.Invoke(ref p, stream, count);
            if (_cdSetVector == null || curves == null) return;
            for (int j = 0; j < count && j < curves.Length; j++)
            {
                if (curves[j] == null) continue;
                ParticleSystem.MinMaxCurveBlittable b = curves[j];
                _cdSetVector(ref p, stream, j, ref b);
            }
        }

        internal static void SetCustomDataColor(ParticleSystem ps, int stream, ParticleSystem.MinMaxGradient grad)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _cdSetMode?.Invoke(ref p, stream, (int)ParticleSystemCustomDataMode.Color);
            if (_cdSetColor == null || grad == null) return;
            ParticleSystem.MinMaxGradientBlittable b = grad;
            _cdSetColor(ref p, stream, ref b);
        }

        internal static void SetCustomDataDisabled(ParticleSystem ps, int stream)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _cdSetMode?.Invoke(ref p, stream, (int)ParticleSystemCustomDataMode.Disabled);
        }

        internal static void ConfigureVelocity(ParticleSystem ps, ParticleSystemSimulationSpace space,
            ParticleSystem.MinMaxCurve x, ParticleSystem.MinMaxCurve y, ParticleSystem.MinMaxCurve z,
            ParticleSystem.MinMaxCurve ox, ParticleSystem.MinMaxCurve oy, ParticleSystem.MinMaxCurve oz,
            ParticleSystem.MinMaxCurve oox, ParticleSystem.MinMaxCurve ooy, ParticleSystem.MinMaxCurve ooz,
            ParticleSystem.MinMaxCurve radial, ParticleSystem.MinMaxCurve spdMod)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _velEnabled?.Invoke(ref p, true);
            _velSpace?.Invoke(ref p, (int)space);
            InvokeCurve(_velX, ref p, x); InvokeCurve(_velY, ref p, y); InvokeCurve(_velZ, ref p, z);
            InvokeCurve(_velOrbX, ref p, ox); InvokeCurve(_velOrbY, ref p, oy); InvokeCurve(_velOrbZ, ref p, oz);
            InvokeCurve(_velOrbOffX, ref p, oox); InvokeCurve(_velOrbOffY, ref p, ooy); InvokeCurve(_velOrbOffZ, ref p, ooz);
            InvokeCurve(_velRadial, ref p, radial);
            InvokeCurve(_velSpdMod, ref p, spdMod);
        }

        internal static void ConfigureNoise(ParticleSystem ps, bool separateAxes,
            ParticleSystem.MinMaxCurve strOrX, ParticleSystem.MinMaxCurve strY, ParticleSystem.MinMaxCurve strZ,
            float freq, bool damping, int octaves, float octMul, float octScale,
            ParticleSystemNoiseQuality quality, ParticleSystem.MinMaxCurve scroll,
            bool remapEnabled, ParticleSystem.MinMaxCurve remap,
            ParticleSystem.MinMaxCurve posAmt, ParticleSystem.MinMaxCurve rotAmt, ParticleSystem.MinMaxCurve sizeAmt)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _noiseEnabled?.Invoke(ref p, true);
            _noiseSepAxes?.Invoke(ref p, separateAxes);
            if (separateAxes)
            {
                InvokeCurve(_noiseStrX, ref p, strOrX);
                InvokeCurve(_noiseStrY, ref p, strY);
                InvokeCurve(_noiseStrZ, ref p, strZ);
            }
            else InvokeCurve(_noiseStr, ref p, strOrX);
            _noiseFreq?.Invoke(ref p, freq);
            _noiseDamping?.Invoke(ref p, damping);
            _noiseOctaveCount?.Invoke(ref p, octaves);
            _noiseOctaveMul?.Invoke(ref p, octMul);
            _noiseOctaveScale?.Invoke(ref p, octScale);
            _noiseQuality?.Invoke(ref p, (int)quality);
            InvokeCurve(_noiseScroll, ref p, scroll);
            _noiseRemapEnabled?.Invoke(ref p, remapEnabled);
            if (remapEnabled) InvokeCurve(_noiseRemap, ref p, remap);
            InvokeCurve(_noisePosAmt, ref p, posAmt);
            InvokeCurve(_noiseRotAmt, ref p, rotAmt);
            InvokeCurve(_noiseSizeAmt, ref p, sizeAmt);
        }

        internal static void ConfigureTrails(ParticleSystem ps, ParticleSystemTrailMode mode, float ratio,
            ParticleSystem.MinMaxCurve lifetime, float minVertDist, ParticleSystemTrailTextureMode texMode,
            int ribbonCount, float shadowBias, bool worldSpace, bool dieWithParticles, bool sizeAffectsWidth,
            bool sizeAffectsLifetime, bool inheritColor, bool genLighting, bool splitRibbons, bool attachRibbons,
            ParticleSystem.MinMaxGradient colorOverLifetime, ParticleSystem.MinMaxGradient colorOverTrail,
            ParticleSystem.MinMaxCurve widthOverTrail)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _trEnabled?.Invoke(ref p, true);
            _trMode?.Invoke(ref p, (int)mode);
            _trRatio?.Invoke(ref p, ratio);
            InvokeCurve(_trLifetime, ref p, lifetime);
            _trMinVertDist?.Invoke(ref p, minVertDist);
            _trTexMode?.Invoke(ref p, (int)texMode);
            _trRibbonCount?.Invoke(ref p, ribbonCount);
            _trShadowBias?.Invoke(ref p, shadowBias);
            _trWorldSpace?.Invoke(ref p, worldSpace);
            _trDieWithParticles?.Invoke(ref p, dieWithParticles);
            _trSizeAffectsWidth?.Invoke(ref p, sizeAffectsWidth);
            _trSizeAffectsLifetime?.Invoke(ref p, sizeAffectsLifetime);
            _trInheritColor?.Invoke(ref p, inheritColor);
            _trGenLighting?.Invoke(ref p, genLighting);
            _trSplitRibbons?.Invoke(ref p, splitRibbons);
            _trAttachRibbons?.Invoke(ref p, attachRibbons);
            InvokeGrad(_trColorOverLifetime, ref p, colorOverLifetime);
            InvokeGrad(_trColorOverTrail, ref p, colorOverTrail);
            InvokeCurve(_trWidthOverTrail, ref p, widthOverTrail);
        }

        internal static void ConfigureForce(ParticleSystem ps, ParticleSystemSimulationSpace space,
            ParticleSystem.MinMaxCurve x, ParticleSystem.MinMaxCurve y, ParticleSystem.MinMaxCurve z, bool randomized)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _forceEnabled?.Invoke(ref p, true);
            _forceSpace?.Invoke(ref p, (int)space);
            InvokeCurve(_forceX, ref p, x);
            InvokeCurve(_forceY, ref p, y);
            InvokeCurve(_forceZ, ref p, z);
            _forceRandomized?.Invoke(ref p, randomized);
        }
    }
}
