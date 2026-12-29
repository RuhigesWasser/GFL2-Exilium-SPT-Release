using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Gfl2.MainMenu
{
    // Unity 6 IL2CPP managed code stripping removes unused ParticleSystem module wrapper structs
    // (ShapeModule, NoiseModule, ColorOverLifetimeModule, SizeOverLifetimeModule, VelocityOverLifetimeModule,
    // TextureSheetAnimationModule), while the native UnityPlayer engine retains the underlying C++ ICalls.
    // All ParticleSystem.*Module structs are a single IntPtr (m_ParticleSystem) passed by pointer (ref IntPtr).
    internal static class Il2CppParticleCompat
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
        private delegate void SetCurveFn(ref IntPtr self, ref ParticleSystem.MinMaxCurveBlittable value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetGradFn(ref IntPtr self, ref ParticleSystem.MinMaxGradientBlittable value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetObjFn(ref IntPtr self);

        private static bool _probed;
        private static int _resolvedCount;
        private static int _totalCount;

        private static SetBoolFn _shapeEnabled;
        private static SetIntFn _shapeType;
        private static SetFloatFn _shapeRadius, _shapeRadiusThickness, _shapeAngle, _shapeArc, _shapeRandDir, _shapeSphDir;
        private static SetVec3Fn _shapeScale, _shapePos, _shapeRot;
        private static GetObjFn _shapeMesh, _shapeMr, _shapeSmr;

        private static SetBoolFn _noiseEnabled;
        private static SetFloatFn _noiseStrengthMul, _noiseFreq, _noiseScrollMul;
        private static SetCurveFn _noisePosAmt;

        private static SetBoolFn _colEnabled;
        private static SetGradFn _colGrad;

        private static SetBoolFn _sizeEnabled;
        private static SetCurveFn _sizeCurve;

        private static SetBoolFn _velEnabled;
        private static SetIntFn _velSpace;
        private static SetFloatFn _velX, _velY, _velZ;

        private static SetBoolFn _texEnabled;
        private static SetIntFn _texNumX, _texNumY, _texCycle;

        private static T Resolve<T>(string icall) where T : Delegate
        {
            _totalCount++;
            IntPtr ptr = IL2CPP.il2cpp_resolve_icall(icall);
            if (ptr == IntPtr.Zero) return null;
            _resolvedCount++;
            return Marshal.GetDelegateForFunctionPointer<T>(ptr);
        }

        private static void EnsureProbed()
        {
            if (_probed) return;
            _probed = true;

            const string shape = "UnityEngine.ParticleSystem/ShapeModule::";
            _shapeEnabled = Resolve<SetBoolFn>(shape + "set_enabled");
            _shapeType = Resolve<SetIntFn>(shape + "set_shapeType");
            _shapeRadius = Resolve<SetFloatFn>(shape + "set_radius");
            _shapeRadiusThickness = Resolve<SetFloatFn>(shape + "set_radiusThickness");
            _shapeAngle = Resolve<SetFloatFn>(shape + "set_angle");
            _shapeArc = Resolve<SetFloatFn>(shape + "set_arc");
            _shapeScale = Resolve<SetVec3Fn>(shape + "set_scale_Injected");
            _shapePos = Resolve<SetVec3Fn>(shape + "set_position_Injected");
            _shapeRot = Resolve<SetVec3Fn>(shape + "set_rotation_Injected");
            _shapeRandDir = Resolve<SetFloatFn>(shape + "set_randomDirectionAmount");
            _shapeSphDir = Resolve<SetFloatFn>(shape + "set_sphericalDirectionAmount");
            _shapeMesh = Resolve<GetObjFn>(shape + "get_mesh_Injected");
            _shapeMr = Resolve<GetObjFn>(shape + "get_meshRenderer_Injected");
            _shapeSmr = Resolve<GetObjFn>(shape + "get_skinnedMeshRenderer_Injected");

            const string noise = "UnityEngine.ParticleSystem/NoiseModule::";
            _noiseEnabled = Resolve<SetBoolFn>(noise + "set_enabled");
            _noiseStrengthMul = Resolve<SetFloatFn>(noise + "set_strengthMultiplier");
            _noiseFreq = Resolve<SetFloatFn>(noise + "set_frequency");
            _noiseScrollMul = Resolve<SetFloatFn>(noise + "set_scrollSpeedMultiplier");
            _noisePosAmt = Resolve<SetCurveFn>(noise + "set_positionAmountBlittable_Injected");

            const string col = "UnityEngine.ParticleSystem/ColorOverLifetimeModule::";
            _colEnabled = Resolve<SetBoolFn>(col + "set_enabled");
            _colGrad = Resolve<SetGradFn>(col + "set_colorBlittable_Injected");

            const string size = "UnityEngine.ParticleSystem/SizeOverLifetimeModule::";
            _sizeEnabled = Resolve<SetBoolFn>(size + "set_enabled");
            _sizeCurve = Resolve<SetCurveFn>(size + "set_sizeBlittable_Injected");

            const string vel = "UnityEngine.ParticleSystem/VelocityOverLifetimeModule::";
            _velEnabled = Resolve<SetBoolFn>(vel + "set_enabled");
            _velSpace = Resolve<SetIntFn>(vel + "set_space");
            _velX = Resolve<SetFloatFn>(vel + "set_xMultiplier");
            _velY = Resolve<SetFloatFn>(vel + "set_yMultiplier");
            _velZ = Resolve<SetFloatFn>(vel + "set_zMultiplier");

            const string tex = "UnityEngine.ParticleSystem/TextureSheetAnimationModule::";
            _texEnabled = Resolve<SetBoolFn>(tex + "set_enabled");
            _texNumX = Resolve<SetIntFn>(tex + "set_numTilesX");
            _texNumY = Resolve<SetIntFn>(tex + "set_numTilesY");
            _texCycle = Resolve<SetIntFn>(tex + "set_cycleCount");

            Plugin.Log?.LogInfo($"[Bridge] ParticleSystem ICall compat resolved {_resolvedCount}/{_totalCount} native bindings{(_colGrad == null ? " (ColorOverLifetime using zero-GC pre-cull driver)" : "")}.");
        }

        private const int LutSize = 128;
        private sealed class ColorOverLifetimeEntry
        {
            public ParticleSystem Ps;
            public Color[] Lut;
            public Color BaseMin;
            public Color BaseMax;
            public bool TwoColors;
        }

        private static readonly List<ColorOverLifetimeEntry> _colEntries = new List<ColorOverLifetimeEntry>(16);
        private static Il2CppStructArray<ParticleSystem.Particle> _sharedParticleBuf;
        private static Camera.CameraCallback _preCullCb;
        private static int _lastColUpdateFrame = -1;

        private static Color[] BakeGradientLut(Gradient grad)
        {
            var lut = new Color[LutSize];
            const float inv = 1f / (LutSize - 1);
            for (int i = 0; i < LutSize; i++) lut[i] = grad.Evaluate(i * inv);
            return lut;
        }

        private static ColorOverLifetimeEntry FindColorDriver(ParticleSystem ps)
        {
            IntPtr targetPtr = ps.Pointer;
            for (int i = _colEntries.Count - 1; i >= 0; i--)
            {
                var e = _colEntries[i];
                if (!e.Ps) { _colEntries.RemoveAt(i); continue; }
                if (e.Ps.Pointer == targetPtr) return e;
            }
            return null;
        }

        // Window calibration runs after SpawnVfx. The pre-cull fallback rebuilds every
        // particle's colour, so it must use the same range as newly emitted particles.
        internal static void SetStartColorRange(ParticleSystem ps, Color min, Color max)
        {
            if (!ps) return;
            var main = ps.main;
            main.startColor = new ParticleSystem.MinMaxGradient(min, max);
            var driver = FindColorDriver(ps);
            if (driver == null) return;
            driver.BaseMin = min;
            driver.BaseMax = max;
            driver.TwoColors = true;
        }

        private static void RegisterColorOverLifetimeDriver(ParticleSystem ps, Color[] lut, Color startColor)
        {
            var existing = FindColorDriver(ps);
            if (existing == null)
            {
                existing = new ColorOverLifetimeEntry { Ps = ps };
                _colEntries.Add(existing);
            }
            existing.Lut = lut;
            // Use the value supplied by the builder. Reading a native MinMaxGradient
            // back through the stripped IL2CPP bindings is unsafe on this client.
            existing.BaseMin = existing.BaseMax = startColor;
            existing.TwoColors = false;
            if (_preCullCb == null)
            {
                _preCullCb = (Camera.CameraCallback)OnPreCullUpdateColors;
                Camera.onPreCull += _preCullCb;
            }
        }

        private static void UnregisterColorOverLifetimeDriver(ParticleSystem ps)
        {
            if (!ps || _colEntries.Count == 0) return;
            IntPtr targetPtr = ps.Pointer;
            for (int i = _colEntries.Count - 1; i >= 0; i--)
            {
                var e = _colEntries[i];
                if (!e.Ps || e.Ps.Pointer == targetPtr) _colEntries.RemoveAt(i);
            }
        }

        private static float SeedHash01(uint seed)
        {
            seed ^= seed >> 16;
            seed *= 0x7feb352du;
            seed ^= seed >> 15;
            seed *= 0x846ca68bu;
            seed ^= seed >> 16;
            return (seed & 0xFFFFu) * (1f / 65535f);
        }

        private static void OnPreCullUpdateColors(Camera cam)
        {
            int frame = Time.frameCount;
            if (frame == _lastColUpdateFrame) return;
            _lastColUpdateFrame = frame;
            int entryCount = _colEntries.Count;
            if (entryCount == 0) return;
            for (int i = entryCount - 1; i >= 0; i--)
            {
                var e = _colEntries[i];
                var ps = e.Ps;
                if (!ps) { _colEntries.RemoveAt(i); continue; }
                if (!ps.gameObject.activeInHierarchy) continue;
                int count = ps.particleCount;
                if (count <= 0) continue;
                if (count > 4096) count = 4096;
                if (_sharedParticleBuf == null || _sharedParticleBuf.Length < count)
                {
                    int cap = 128;
                    while (cap < count) cap <<= 1;
                    _sharedParticleBuf = new Il2CppStructArray<ParticleSystem.Particle>(cap);
                }
                int got = ps.GetParticles(_sharedParticleBuf, count);
                if (got <= 0) continue;
                var lut = e.Lut;
                bool twoColors = e.TwoColors;
                Color bMin = e.BaseMin;
                Color bMax = e.BaseMax;
                for (int k = 0; k < got; k++)
                {
                    var p = _sharedParticleBuf[k];
                    float sl = p.m_StartLifetime;
                    float age01 = sl > 1e-5f ? 1f - (p.m_Lifetime / sl) : 0f;
                    int idx = (int)(age01 * (LutSize - 1) + 0.5f);
                    if (idx < 0) idx = 0;
                    else if (idx >= LutSize) idx = LutSize - 1;
                    Color g = lut[idx];
                    float br, bg, bb, ba;
                    if (twoColors)
                    {
                        float f = SeedHash01(p.m_RandomSeed);
                        br = bMin.r + (bMax.r - bMin.r) * f;
                        bg = bMin.g + (bMax.g - bMin.g) * f;
                        bb = bMin.b + (bMax.b - bMin.b) * f;
                        ba = bMin.a + (bMax.a - bMin.a) * f;
                    }
                    else
                    {
                        br = bMin.r; bg = bMin.g; bb = bMin.b; ba = bMin.a;
                    }
                    int r = (int)(br * g.r * 255f + 0.5f);
                    int gr = (int)(bg * g.g * 255f + 0.5f);
                    int b = (int)(bb * g.b * 255f + 0.5f);
                    int a = (int)(ba * g.a * 255f + 0.5f);
                    p.m_StartColor = new Color32(
                        (byte)(r < 0 ? 0 : (r > 255 ? 255 : r)),
                        (byte)(gr < 0 ? 0 : (gr > 255 ? 255 : gr)),
                        (byte)(b < 0 ? 0 : (b > 255 ? 255 : b)),
                        (byte)(a < 0 ? 0 : (a > 255 ? 255 : a)));
                    _sharedParticleBuf[k] = p;
                }
                ps.SetParticles(_sharedParticleBuf, got);
            }
        }

        internal static void SetShapeBox(ParticleSystem ps, Vector3 scale, Vector3 pos, Vector3 rot)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _shapeEnabled?.Invoke(ref p, true);
            _shapeType?.Invoke(ref p, (int)ParticleSystemShapeType.Box);
            _shapeScale?.Invoke(ref p, ref scale);
            _shapePos?.Invoke(ref p, ref pos);
            _shapeRot?.Invoke(ref p, ref rot);
        }

        internal static void ConfigureShape(
            ParticleSystem ps, bool enabled, ParticleSystemShapeType type,
            float radius, bool hasRadiusThickness, float radiusThickness,
            float angle, bool hasArc, float arc, Vector3 scale,
            bool hasV8, Vector3 pos, Vector3 rot, float randDir, float sphDir)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _shapeEnabled?.Invoke(ref p, enabled);
            if (!enabled) return;
            _shapeType?.Invoke(ref p, (int)type);
            _shapeRadius?.Invoke(ref p, radius);
            if (hasRadiusThickness) _shapeRadiusThickness?.Invoke(ref p, radiusThickness);
            _shapeAngle?.Invoke(ref p, angle);
            if (hasArc) _shapeArc?.Invoke(ref p, arc);
            _shapeScale?.Invoke(ref p, ref scale);
            if (hasV8)
            {
                _shapePos?.Invoke(ref p, ref pos);
                _shapeRot?.Invoke(ref p, ref rot);
                _shapeRandDir?.Invoke(ref p, randDir);
                _shapeSphDir?.Invoke(ref p, sphDir);
            }
        }

        internal static void ConfigureNoise(ParticleSystem ps, bool enabled, float strength, float freq, float scrollSpeed, float posAmount)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _noiseEnabled?.Invoke(ref p, enabled);
            if (!enabled) return;
            _noiseStrengthMul?.Invoke(ref p, strength);
            _noiseFreq?.Invoke(ref p, freq);
            _noiseScrollMul?.Invoke(ref p, scrollSpeed);
            if (_noisePosAmt != null)
            {
                ParticleSystem.MinMaxCurveBlittable b = new ParticleSystem.MinMaxCurve(posAmount);
                _noisePosAmt.Invoke(ref p, ref b);
            }
        }

        internal static void ConfigureColorOverLifetime(ParticleSystem ps, Gradient gradient, Color startColor)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            if (gradient == null)
            {
                _colEnabled?.Invoke(ref p, false);
                UnregisterColorOverLifetimeDriver(ps);
                return;
            }
            if (_colGrad != null)
            {
                _colEnabled?.Invoke(ref p, true);
                var mmg = new ParticleSystem.MinMaxGradient(gradient);
                ParticleSystem.MinMaxGradientBlittable b = mmg;
                _colGrad.Invoke(ref p, ref b);
                UnregisterColorOverLifetimeDriver(ps);
            }
            else
            {
                _colEnabled?.Invoke(ref p, false);
                RegisterColorOverLifetimeDriver(ps, BakeGradientLut(gradient), startColor);
            }
        }

        internal static void ConfigureSizeOverLifetime(ParticleSystem ps, bool enabled, ParticleSystem.MinMaxCurve curve = null)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _sizeEnabled?.Invoke(ref p, enabled);
            if (enabled && curve != null && _sizeCurve != null)
            {
                ParticleSystem.MinMaxCurveBlittable b = curve;
                _sizeCurve.Invoke(ref p, ref b);
            }
        }

        internal static void ConfigureVelocityOverLifetime(ParticleSystem ps, bool enabled, ParticleSystemSimulationSpace space, Vector3 linear)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            _velEnabled?.Invoke(ref p, enabled);
            if (!enabled) return;
            _velSpace?.Invoke(ref p, (int)space);
            _velX?.Invoke(ref p, linear.x);
            _velY?.Invoke(ref p, linear.y);
            _velZ?.Invoke(ref p, linear.z);
        }

        internal static bool SupportsTextureGrid
        {
            get
            {
                EnsureProbed();
                return _texEnabled != null && _texNumX != null && _texNumY != null;
            }
        }

        internal static void ConfigureTextureSheet(ParticleSystem ps, bool enabled, int tilesX, int tilesY, int cycleCount)
        {
            if (!ps) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            bool useGrid = enabled && SupportsTextureGrid;
            _texEnabled?.Invoke(ref p, useGrid);
            if (!useGrid) return;
            _texNumX(ref p, tilesX);
            _texNumY(ref p, tilesY);
            _texCycle?.Invoke(ref p, cycleCount);
        }

        internal static void KeepShapeMeshes(ParticleSystem ps, Action<Mesh> keepReadable)
        {
            if (!ps || keepReadable == null) return;
            EnsureProbed();
            IntPtr p = ps.Pointer;
            if (_shapeMesh != null)
            {
                IntPtr mPtr = _shapeMesh(ref p);
                if (mPtr != IntPtr.Zero) keepReadable(new Mesh(mPtr));
            }
            if (_shapeMr != null)
            {
                IntPtr mrPtr = _shapeMr(ref p);
                if (mrPtr != IntPtr.Zero)
                {
                    var mr = new MeshRenderer(mrPtr);
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null) keepReadable(mf.sharedMesh);
                }
            }
            if (_shapeSmr != null)
            {
                IntPtr smrPtr = _shapeSmr(ref p);
                if (smrPtr != IntPtr.Zero)
                {
                    var smr = new SkinnedMeshRenderer(smrPtr);
                    keepReadable(smr.sharedMesh);
                }
            }
        }
    }
}
