using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    internal struct ReflectionProbeBlendCompat
    {
        public ReflectionProbe probe;
        public float weight;
    }

    internal static class WardrobeIl2CppCompat
    {
        private static bool _typesRegistered;

        // Safe type lookup that never triggers HarmonyX AccessTools.GetTypesFromAssembly on __Generated.
        internal static Type FindTypeSafe(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            var asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                var asm = asms[i];
                if (asm == null || asm.IsDynamic) continue;
                string name = asm.GetName().Name;
                if (string.Equals(name, "__Generated", StringComparison.Ordinal)) continue;
                try
                {
                    var t = asm.GetType(fullName, false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        internal static void RegisterTypes()
        {
            if (_typesRegistered) return;
            _typesRegistered = true;

            // Default ClassInjector.RegisterTypeInIl2Cpp<T>() automatically expands declared & inherited
            // IL2CPP interfaces (including IEventSystemHandler), preventing ExecuteEvents NREs.
            ClassInjector.RegisterTypeInIl2Cpp<DestroyerAppearance>();
            ClassInjector.RegisterTypeInIl2Cpp<EarlyWeaponShiftRestorer>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureFxAnimator>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureFxCoverage>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureFxExpiry>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureFxClock>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureFxGradient>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureHeldModel>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureSpin>();
            ClassInjector.RegisterTypeInIl2Cpp<SignatureVisualLease>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2HoverCallbacks>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2HexSwitchGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2ReticleGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2AnimatedEqGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2SweepBeamGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<LockerButton>();
            ClassInjector.RegisterTypeInIl2Cpp<LockerIcon>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2ChamferGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2VignetteGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2StripeGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<LockerFinish>();
            ClassInjector.RegisterTypeInIl2Cpp<WardrobeUI.RefitTabHoverPolish>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2WheelCatcher>();
            ClassInjector.RegisterTypeInIl2Cpp<Gfl2CloudHoloRingsGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<FinishRailScroll>();
            RegisterNativePageIfNeeded();
        }

        private static void RegisterNativePageIfNeeded()
        {
            ClassInjector.RegisterTypeInIl2Cpp<WardrobeUI.NativePage>(new RegisterTypeOptions
            {
                Interfaces = new Il2CppInterfaceCollection(new[] { typeof(EFT.UI.ITabController) })
            });
        }

        // Unity 6000.5 strips Renderer.GetClosestReflectionProbes & ReflectionProbeBlendInfo.
        // Cache active scene ReflectionProbes every ~2s and score by bounds containment + importance + distance.
        private static ReflectionProbe[] _cachedProbes = Array.Empty<ReflectionProbe>();
        private static float _nextProbeScanAt = -99f;

        internal static void GetClosestReflectionProbes(Renderer renderer, List<ReflectionProbeBlendCompat> results,
            Predicate<ReflectionProbe> eligible = null)
        {
            results.Clear();
            if (!renderer) return;
            float now = Time.unscaledTime;
            if (now >= _nextProbeScanAt || _cachedProbes == null)
            {
                _nextProbeScanAt = now + 2f;
                var found = UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                if (found != null && found.Length > 0)
                {
                    _cachedProbes = new ReflectionProbe[found.Length];
                    for (int i = 0; i < found.Length; i++) _cachedProbes[i] = found[i];
                }
                else
                {
                    _cachedProbes = Array.Empty<ReflectionProbe>();
                }
            }
            if (_cachedProbes.Length == 0) return;

            Vector3 pos = renderer.bounds.center;
            ReflectionProbe best1 = null, best2 = null;
            float score1 = -1f, score2 = -1f;
            int imp1 = int.MinValue, imp2 = int.MinValue;

            for (int i = 0; i < _cachedProbes.Length; i++)
            {
                var p = _cachedProbes[i];
                if (!p || !p.isActiveAndEnabled) continue;
                Bounds b = p.bounds;
                if (!b.Contains(pos)) continue;
                Vector3 ext = b.extents;
                float dx = ext.x > 1e-4f ? Math.Abs(pos.x - b.center.x) / ext.x : 1f;
                float dy = ext.y > 1e-4f ? Math.Abs(pos.y - b.center.y) / ext.y : 1f;
                float dz = ext.z > 1e-4f ? Math.Abs(pos.z - b.center.z) / ext.z : 1f;
                float edge = Math.Max(dx, Math.Max(dy, dz));
                float w = Mathf.Clamp01(1f - edge * 0.85f);
                int imp = p.importance;
                bool first = imp > imp1 || (imp == imp1 && w > score1);
                bool second = imp > imp2 || (imp == imp2 && w > score2);
                // Single-cube consumers need a stable winner across unordered scene scans.
                if (eligible != null && imp == imp1 && w == score1 && best1 != null)
                    first = p.GetInstanceID() < best1.GetInstanceID();
                if (!first && !second) continue;
                // Reject unsuitable textures before they can displace a usable local probe.
                if (eligible != null ? !eligible(p) : p.texture == null) continue;
                if (first)
                {
                    best2 = best1; score2 = score1; imp2 = imp1;
                    best1 = p; score1 = w; imp1 = imp;
                }
                else
                {
                    best2 = p; score2 = w; imp2 = imp;
                }
            }

            if (best1 != null)
            {
                if (best2 != null && score2 > 0.01f)
                {
                    float sum = score1 + score2;
                    results.Add(new ReflectionProbeBlendCompat { probe = best1, weight = score1 / sum });
                    results.Add(new ReflectionProbeBlendCompat { probe = best2, weight = score2 / sum });
                }
                else
                {
                    results.Add(new ReflectionProbeBlendCompat { probe = best1, weight = 1f });
                }
            }
        }

        // Safe identity comparison across IL2CPP managed wrapper boundaries.
        internal static bool SameNative(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ia && b is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ib)
                return ia.Pointer == ib.Pointer;
            return false;
        }

        internal static void SetBufferData<T>(ComputeBuffer cb, T[] data) where T : unmanaged
        {
            if (cb == null || data == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<T>(data);
            cb.SetData(arr.Cast<Il2CppSystem.Array>());
        }

        private static int _gbGetDataIcall = -1;
        private static int _meshVboIcall = -1;
        private static int _meshIboIcall = -1;
        private static bool _gbGetDataWarned;

        private static int _matMatrixArrayIcall = -1;
        private static int _cbGlobalMatrixArrayIcall = -1;
        private static int _shaderGlobalMatrixArrayIcall = -1;
        private static int _matRenderTexSubIcall = -1;
        private static int _tex3DGetPixelBilinearIcall = -1;
        private static int _cbEnableScissorIcall = -1;
        private static int _cbDisableScissorIcall = -1;
        private static int _computeGroupSizeIcall = -1;
        private static int _rendGetMpbIdxIcall = -1;
        private static int _reflProbeDefaultTexIcall = -1;
        private static bool _renderIcallAudited;

        private static bool ProbeIcall(ref int cache, string sig)
        {
            if (cache < 0)
                cache = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(sig) != IntPtr.Zero ? 1 : 0;
            return cache != 0;
        }

        internal static bool HasMaterialMatrixArray => ProbeIcall(ref _matMatrixArrayIcall, "UnityEngine.Material::SetMatrixArrayImpl_Injected");
        internal static bool HasCbGlobalMatrixArray => ProbeIcall(ref _cbGlobalMatrixArrayIcall, "UnityEngine.Rendering.CommandBuffer::SetGlobalMatrixArray_Injected");
        internal static bool HasShaderGlobalMatrixArray => ProbeIcall(ref _shaderGlobalMatrixArrayIcall, "UnityEngine.Shader::SetGlobalMatrixArrayImpl_Injected");
        internal static bool HasMaterialRenderTexSubElement => ProbeIcall(ref _matRenderTexSubIcall, "UnityEngine.Material::SetRenderTextureImpl_Injected");
        internal static bool HasTex3DGetPixelBilinear => ProbeIcall(ref _tex3DGetPixelBilinearIcall, "UnityEngine.Texture3D::GetPixelBilinearImpl_Injected");
        internal static bool HasCbScissorRect =>
            ProbeIcall(ref _cbEnableScissorIcall, "UnityEngine.Rendering.CommandBuffer::EnableScissorRect_Injected") &&
            ProbeIcall(ref _cbDisableScissorIcall, "UnityEngine.Rendering.CommandBuffer::DisableScissorRect_Injected");
        internal static bool HasComputeThreadGroupSizes => ProbeIcall(ref _computeGroupSizeIcall, "UnityEngine.ComputeShader::GetKernelThreadGroupSizes_Injected");
        internal static bool HasRendererGetPropertyBlockMaterialIndex => ProbeIcall(ref _rendGetMpbIdxIcall, "UnityEngine.Renderer::Internal_GetPropertyBlockMaterialIndex_Injected");
        internal static bool HasReflectionProbeDefaultTexture => ProbeIcall(ref _reflProbeDefaultTexIcall, "UnityEngine.ReflectionProbe::get_defaultTexture_Injected");

        internal static void SetMaterialDepthTexture(Material mat, int id, RenderTexture rt)
        {
            if (mat == null) return;
            if (HasMaterialRenderTexSubElement && rt != null)
                mat.SetTexture(id, rt, RenderTextureSubElement.Depth);
            else
                mat.SetTexture(id, rt);
        }

        internal static void SetMaterialMatrixArrayIfSupported(Material mat, int id, Matrix4x4[] values)
        {
            if (mat == null || values == null || values.Length == 0) return;
            if (HasMaterialMatrixArray)
                mat.SetMatrixArray(id, values);
            else if (!HasCbGlobalMatrixArray && !HasShaderGlobalMatrixArray)
                mat.SetMatrix(id, values[0]);
        }

        internal static void SetGlobalMatrixArrayFallback(CommandBuffer cb, int id, Matrix4x4[] values)
        {
            if (HasMaterialMatrixArray || values == null || values.Length == 0) return;
            if (HasCbGlobalMatrixArray && cb != null)
                cb.SetGlobalMatrixArray(id, values);
            else if (HasShaderGlobalMatrixArray)
                Shader.SetGlobalMatrixArray(id, values);
        }

        internal static void LogRenderingICallAudit()
        {
            if (_renderIcallAudited) return;
            _renderIcallAudited = true;
            string[] probes =
            {
                "UnityEngine.Material::SetMatrixArrayImpl_Injected",
                "UnityEngine.Rendering.CommandBuffer::SetGlobalMatrixArray_Injected",
                "UnityEngine.Shader::SetGlobalMatrixArrayImpl_Injected",
                "UnityEngine.MaterialPropertyBlock::SetMatrixArrayImpl_Injected",
                "UnityEngine.Material::SetRenderTextureImpl_Injected",
                "UnityEngine.MaterialPropertyBlock::SetRenderTextureImpl_Injected",
                "UnityEngine.Material::SetConstantBufferImpl_Injected",
                "UnityEngine.Rendering.CommandBuffer::EnableScissorRect_Injected",
                "UnityEngine.Rendering.CommandBuffer::DisableScissorRect_Injected",
                "UnityEngine.Texture3D::GetPixelBilinearImpl_Injected",
                "UnityEngine.Texture3D::SetPixelDataImpl_Injected",
                "UnityEngine.Texture2D::GetPixelImpl_Injected",
                "UnityEngine.Texture2D::LoadRawTextureDataImplArray_Injected",
                "UnityEngine.Texture::get_updateCount_Injected",
                "UnityEngine.Texture::get_anisoLevel_Injected",
                "UnityEngine.Texture::get_wrapModeU_Injected",
                "UnityEngine.Texture::get_wrapModeV_Injected",
                "UnityEngine.RenderTexture::get_antiAliasing_Injected",
                "UnityEngine.Camera::get_scaledPixelWidth_Injected",
                "UnityEngine.Camera::get_scaledPixelHeight_Injected",
                "UnityEngine.Shader::GetGlobalFloatImpl",
                "UnityEngine.Shader::GetGlobalVectorImpl_Injected",
                "UnityEngine.Shader::Internal_FindPassTagValue_Injected",
                "UnityEngine.Material::GetPassName_Injected",
                "UnityEngine.Material::GetShaderPassEnabled_Injected",
                "UnityEngine.Material::SetShaderPassEnabled_Injected",
                "UnityEngine.RenderSettings::get_sun_Injected",
                "UnityEngine.RenderSettings::get_ambientProbe_Injected",
                "UnityEngine.LightmapSettings::get_lightProbes_Injected",
                "UnityEngine.LightProbes::get_count_Injected",
                "UnityEngine.LightProbes::GetInterpolatedProbe_Injected",
                "UnityEngine.ReflectionProbe::get_intensity_Injected",
                "UnityEngine.ReflectionProbe::get_texture_Injected",
                "UnityEngine.ReflectionProbe::get_textureHDRDecodeValues_Injected",
                "UnityEngine.Rendering.SphericalHarmonicsL2::EvaluateInternal_Injected",
                "UnityEngine.ComputeShader::GetKernelThreadGroupSizes_Injected",
                "UnityEngine.Rendering.AsyncGPUReadbackRequest::WaitForCompletion",
                "UnityEngine.Light::get_innerSpotAngle_Injected",
                "UnityEngine.Light::get_renderMode_Injected",
                "UnityEngine.Transform::internal_getHierarchyCount_Injected",
                "UnityEngine.Matrix4x4::GetDeterminant"
            };
            var missing = new List<string>();
            int ok = 0;
            for (int i = 0; i < probes.Length; i++)
            {
                if (Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(probes[i]) != IntPtr.Zero) ok++;
                else missing.Add(probes[i]);
            }
            string path = HasMaterialMatrixArray ? "Material" : HasCbGlobalMatrixArray ? "CommandBufferGlobal" : HasShaderGlobalMatrixArray ? "ShaderGlobal" : "SetMatrix0Fallback";
            Rendering.Plugin.Log?.LogInfo($"[GFL2-RenderICall] Resolved {ok}/{probes.Length}; MatrixArrayPath={path}; MISSING=[{string.Join(", ", missing)}]");

            string[] sigProbes =
            {
                "UnityEngine.Shader::get_passCount_Injected",
                "UnityEngine.Renderer::get_localBounds_Injected",
                "UnityEngine.Renderer::Internal_GetPropertyBlockMaterialIndex_Injected",
                "UnityEngine.ReflectionProbe::get_defaultTexture_Injected",
                "UnityEngine.ReflectionProbe::get_defaultTextureHDRDecodeValues_Injected",
                "UnityEngine.Time::get_unscaledTimeAsDouble",
                "UnityEngine.Texture2D::LoadRawTextureDataImpl_Injected",
                "UnityEngine.Texture2D::LoadRawTextureDataImplArray_Injected",
                "UnityEngine.ParticleSystem/EmissionModule::set_burstCount",
                "UnityEngine.ParticleSystem/EmissionModule::SetBurst_Injected",
                "UnityEngine.ParticleSystem/EmissionModule::set_rateOverDistanceBlittable_Injected",
                "UnityEngine.ParticleSystem/MainModule::set_playOnAwake",
                "UnityEngine.ParticleSystem/MainModule::set_useUnscaledTime",
                "UnityEngine.ParticleSystem/MainModule::set_cullingMode",
                "UnityEngine.ParticleSystem/MainModule::set_prewarm",
                "UnityEngine.ParticleSystem/MainModule::set_ringBufferMode",
                "UnityEngine.ParticleSystem/MainModule::get_ringBufferMode",
                "UnityEngine.ParticleSystem/MainModule::set_ringBufferLoopRange_Injected",
                "UnityEngine.ParticleSystem/MainModule::set_scalingMode",
                "UnityEngine.ParticleSystem/MainModule::set_simulationSpace",
                "UnityEngine.ParticleSystem/MainModule::set_simulationSpeed",
                "UnityEngine.ParticleSystem/MainModule::set_startSize3D",
                "UnityEngine.ParticleSystem/MainModule::set_startRotation3D",
                "UnityEngine.ParticleSystem/MainModule::set_flipRotation",
                "UnityEngine.ParticleSystem/LimitVelocityOverLifetimeModule::set_enabled",
                "UnityEngine.ParticleSystem/LimitVelocityOverLifetimeModule::set_space",
                "UnityEngine.ParticleSystem/LimitVelocityOverLifetimeModule::set_separateAxes",
                "UnityEngine.ParticleSystem/LimitVelocityOverLifetimeModule::set_dampen",
                "UnityEngine.ParticleSystem/RotationOverLifetimeModule::set_enabled",
                "UnityEngine.ParticleSystem/RotationOverLifetimeModule::set_separateAxes",
                "UnityEngine.ParticleSystem/SubEmittersModule::set_enabled",
                "UnityEngine.ParticleSystem/SubEmittersModule::AddSubEmitter_Injected",
                "UnityEngine.ParticleSystemRenderer::set_renderMode_Injected",
                "UnityEngine.ParticleSystemRenderer::set_alignment_Injected",
                "UnityEngine.ParticleSystemRenderer::set_mesh_Injected",
                "UnityEngine.ParticleSystemRenderer::SetMeshes_Injected",
                "UnityEngine.ParticleSystemRenderer::SetActiveVertexStreams_Injected",
                "UnityEngine.ParticleSystemRenderer::get_maxParticleSize_Injected",
                "UnityEngine.ParticleSystemRenderer::set_maxParticleSize_Injected",
                "UnityEngine.ParticleSystemRenderer::set_trailMaterial_Injected",
                "UnityEngine.Mesh::GetSubMesh_Injected",
                "UnityEngine.Mesh::SetSubMesh_Injected",
                "UnityEngine.Mesh::SetIndexBufferParams_Injected",
                "UnityEngine.Mesh::GetVertexAttributeOffset_Injected"
            };
            var sigMissing = new List<string>();
            int sigOk = 0;
            for (int i = 0; i < sigProbes.Length; i++)
            {
                if (Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(sigProbes[i]) != IntPtr.Zero) sigOk++;
                else sigMissing.Add(sigProbes[i]);
            }
            Rendering.Plugin.Log?.LogInfo($"[GFL2-SignatureICall] Resolved {sigOk}/{sigProbes.Length}; MISSING=[{string.Join(", ", sigMissing)}]");
        }

        // Unity 6000.5 Il2CppInterop mis-generates GraphicsBuffer.BindingsMarshaller.ConvertToManaged(IntPtr)
        // as `new GraphicsBuffer(rawNativePtr)` (calling the Il2CppObjectBase(IntPtr) wrapper ctor on a raw C++
        // Unity::GraphicsBuffer* instead of allocating a real IL2CPP GraphicsBuffer with m_Ptr = rawNativePtr).
        // Calling .stride/.count/.GetData/.Dispose on that bogus wrapper crashes coreclr with ExecutionEngineException!
        internal static GraphicsBuffer GetMeshVertexBuffer(Mesh mesh, int stream)
        {
            if (mesh == null) return null;
            if (_meshVboIcall < 0)
                _meshVboIcall = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Mesh::GetVertexBufferImpl_Injected") != IntPtr.Zero ? 1 : 0;
            if (_meshVboIcall == 0) return null;
            IntPtr nativeMesh = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(mesh);
            if (nativeMesh == IntPtr.Zero) return null;
            IntPtr rawGb = Mesh.GetVertexBufferImpl_Injected(nativeMesh, stream);
            return WrapRawGraphicsBuffer(rawGb);
        }

        internal static GraphicsBuffer GetMeshIndexBuffer(Mesh mesh)
        {
            if (mesh == null) return null;
            if (_meshIboIcall < 0)
                _meshIboIcall = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.Mesh::GetIndexBufferImpl_Injected") != IntPtr.Zero ? 1 : 0;
            if (_meshIboIcall == 0) return null;
            IntPtr nativeMesh = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(mesh);
            if (nativeMesh == IntPtr.Zero) return null;
            IntPtr rawGb = Mesh.GetIndexBufferImpl_Injected(nativeMesh);
            return WrapRawGraphicsBuffer(rawGb);
        }

        private static GraphicsBuffer WrapRawGraphicsBuffer(IntPtr rawGb)
        {
            if (rawGb == IntPtr.Zero) return null;
            IntPtr cls = Il2CppInterop.Runtime.Il2CppClassPointerStore<GraphicsBuffer>.NativeClassPtr;
            if (cls == IntPtr.Zero) return null;
            IntPtr objPtr = Il2CppInterop.Runtime.IL2CPP.il2cpp_object_new(cls);
            if (objPtr == IntPtr.Zero) return null;
            var gb = new GraphicsBuffer(objPtr);
            gb.m_Ptr = rawGb;
            return gb;
        }

        internal static bool GetBufferData(GraphicsBuffer gb, byte[] dst)
        {
            if (gb == null || !gb.IsValid() || dst == null || dst.Length == 0) return false;
            if (_gbGetDataIcall < 0)
                _gbGetDataIcall = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.GraphicsBuffer::InternalGetData_Injected") != IntPtr.Zero ? 1 : 0;
            if (_gbGetDataIcall == 0)
            {
                if (!_gbGetDataWarned)
                {
                    _gbGetDataWarned = true;
                    Rendering.Plugin.Log?.LogWarning("[GFL2-Compat] GraphicsBuffer::InternalGetData_Injected stripped in Unity 6000.5; GPU mesh readback skipped.");
                }
                return false;
            }
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(dst.Length);
            gb.GetData(arr.Cast<Il2CppSystem.Array>());
            for (int i = 0; i < dst.Length; i++) dst[i] = arr[i];
            return true;
        }

        private static System.Reflection.MethodInfo _eftParseJsonGeneric;
        private static bool _eftParseProbed;

        internal static T ParseEftJson<T>(string json)
        {
            if (string.IsNullOrEmpty(json)) return default;
            if (!_eftParseProbed)
            {
                _eftParseProbed = true;
                foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (!string.Equals(asm.GetName().Name, "Assembly-CSharp", System.StringComparison.Ordinal)) continue;
                    var ext = asm.GetType("JsonExtensions", false);
                    if (ext == null) break;
                    foreach (var m in ext.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                    {
                        if (m.Name != "ParseJsonTo" || !m.IsGenericMethodDefinition) continue;
                        var ps = m.GetParameters();
                        if (ps.Length == 2 && ps[0].ParameterType == typeof(string) &&
                            ps[1].ParameterType.Name.StartsWith("Il2CppReferenceArray", System.StringComparison.Ordinal))
                        {
                            _eftParseJsonGeneric = m;
                            break;
                        }
                    }
                    break;
                }
            }
            if (_eftParseJsonGeneric == null) return default;
            var closed = _eftParseJsonGeneric.MakeGenericMethod(typeof(T));
            return (T)closed.Invoke(null, new object[] { json, null });
        }

        internal static bool LoadImageBytes(Texture2D tex, byte[] bytes, bool markNonReadable = false)
        {
            if (tex == null || bytes == null || bytes.Length == 0) return false;
            return ImageConversion.LoadImage(tex, new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(bytes), markNonReadable);
        }

        internal static Il2CppSystem.Collections.Generic.List<T> ToIl2CppList<T>(System.Collections.Generic.IEnumerable<T> src)
        {
            var list = new Il2CppSystem.Collections.Generic.List<T>();
            if (src != null)
            {
                foreach (var item in src) list.Add(item);
            }
            return list;
        }

        internal static async System.Threading.Tasks.Task AwaitIl2CppTask(Il2CppSystem.Threading.Tasks.Task task, System.Threading.CancellationToken token = default)
        {
            if (task == null) return;
            while (!task.IsCompleted)
            {
                token.ThrowIfCancellationRequested();
                await System.Threading.Tasks.Task.Delay(10, token);
            }
            if (task.IsFaulted)
                throw new InvalidOperationException(task.Exception?.ToString() ?? "IL2CPP task faulted");
            if (task.IsCanceled)
                throw new OperationCanceledException(token);
        }
    }

    // EFT 1.3.5.1 moved BotsGroup.AddEnemy/RemoveEnemy/AddAlly into BotsGroup.BotGroupHostility.
    internal enum EBotEnemyCause
    {
        initial = 0,
        initCauseEnemy = 1,
        addCauseGroup = 2,
        byKill = 3,
        followGetHit = 4,
        warn = 5,
        callBot = 6,
        callForHelp1 = 7,
        callForHelp2 = 8,
        zryachiyLogic = 9,
        pmcBossKill = 10,
        tagillaFindENemy = 11,
        tagillaAlarm = 12,
        attackBTR = 13,
        death = 14
    }

    internal static class BotsGroupSpt50Extensions
    {
        internal static bool AddEnemy(this BotsGroup group, EFT.IPlayer person, EBotEnemyCause cause)
        {
            var h = group?.BotGroupHostility;
            if (h == null || person == null || group.IsAlly(person)) return false;
            // This direct entry bypasses EvaluateHostility. Apply the same protection
            // before calling EFT and never report a protected transition as an enemy add.
            if (EchelonRaidManager.TryGetHostilityOverride(group.Cast<IBotsGroup>(), person, out var status, out var rule))
            {
                h.UpdatePlayerHostilityCollection(person, new HostilityEvaluationResult(status, rule));
                return false;
            }
            return h.UpdatePlayerHostilityCollection(person, new HostilityEvaluationResult(BotHostilityStatus.Enemy, cause.ToString()));
        }

        internal static void RemoveEnemy(this BotsGroup group, EFT.IPlayer person, EBotEnemyCause cause = EBotEnemyCause.initCauseEnemy)
        {
            var h = group?.BotGroupHostility;
            if (h == null || person == null) return;
            try
            {
                if (h.Enemies != null && h.Enemies.ContainsKey(person))
                    h.UpdatePlayerHostilityCollection(person, new HostilityEvaluationResult(BotHostilityStatus.Neutral, "gfl2_remove_enemy"));
            }
            catch { }
        }

        internal static void AddAlly(this BotsGroup group, EFT.IPlayer person)
        {
            var h = group?.BotGroupHostility;
            if (h == null || person == null) return;
            try
            {
                if (h.Allies == null || !h.Allies.ContainsKey(person))
                    h.UpdatePlayerHostilityCollection(person, new HostilityEvaluationResult(BotHostilityStatus.Ally, "gfl2_ally"));
            }
            catch { }
        }
    }
}

namespace BepInEx.Bootstrap
{
    internal static class Chainloader
    {
        public static System.Collections.Generic.Dictionary<string, BepInEx.PluginInfo> PluginInfos =>
            BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance?.Plugins
            ?? new System.Collections.Generic.Dictionary<string, BepInEx.PluginInfo>();
    }
}

namespace UnityEngine
{
    internal static class WardrobeUnityIl2CppExtensions
    {
        private static int _hasSetVertexStreams = -1;

        public static T LoadAsset<T>(this AssetBundle bundle, string name) where T : Object
        {
            if (bundle == null || string.IsNullOrEmpty(name)) return null;
            return bundle.LoadAsset(name, Il2CppInterop.Runtime.Il2CppType.Of<T>())?.TryCast<T>();
        }

        public static T[] LoadAllAssets<T>(this AssetBundle bundle) where T : Object
        {
            if (bundle == null) return System.Array.Empty<T>();
            var raw = bundle.LoadAllAssets(Il2CppInterop.Runtime.Il2CppType.Of<T>());
            if (raw == null || raw.Length == 0) return System.Array.Empty<T>();
            var res = new System.Collections.Generic.List<T>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                var c = raw[i]?.TryCast<T>();
                if (c != null) res.Add(c);
            }
            return res.ToArray();
        }

        public static void GetComponentsInChildren<T>(this Component comp, bool includeInactive, System.Collections.Generic.List<T> results) where T : Component
        {
            results.Clear();
            if (comp == null) return;
            var arr = comp.GetComponentsInChildren<T>(includeInactive);
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void GetComponentsInChildren<T>(this GameObject go, bool includeInactive, System.Collections.Generic.List<T> results) where T : Component
        {
            results.Clear();
            if (go == null) return;
            var arr = go.GetComponentsInChildren<T>(includeInactive);
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void GetVertices(this Mesh mesh, System.Collections.Generic.List<Vector3> results)
        {
            results.Clear();
            if (mesh == null) return;
            var arr = mesh.vertices;
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void SetVertices(this Mesh mesh, System.Collections.Generic.List<Vector3> vertices)
        {
            if (mesh == null || vertices == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(vertices.Count);
            for (int i = 0; i < vertices.Count; i++) arr[i] = vertices[i];
            mesh.vertices = arr;
        }

        public static void GetNormals(this Mesh mesh, System.Collections.Generic.List<Vector3> results)
        {
            results.Clear();
            if (mesh == null) return;
            var arr = mesh.normals;
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void SetNormals(this Mesh mesh, System.Collections.Generic.List<Vector3> normals)
        {
            if (mesh == null || normals == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(normals.Count);
            for (int i = 0; i < normals.Count; i++) arr[i] = normals[i];
            mesh.normals = arr;
        }

        public static void GetTangents(this Mesh mesh, System.Collections.Generic.List<Vector4> results)
        {
            results.Clear();
            if (mesh == null) return;
            var arr = mesh.tangents;
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void SetTangents(this Mesh mesh, System.Collections.Generic.List<Vector4> tangents)
        {
            if (mesh == null || tangents == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(tangents.Count);
            for (int i = 0; i < tangents.Count; i++) arr[i] = tangents[i];
            mesh.tangents = arr;
        }

        public static void GetUVs(this Mesh mesh, int channel, System.Collections.Generic.List<Vector2> results)
        {
            results.Clear();
            if (mesh == null) return;
            var il = new Il2CppSystem.Collections.Generic.List<Vector2>();
            mesh.GetUVs(channel, il);
            for (int i = 0; i < il.Count; i++) results.Add(il[i]);
        }

        public static void SetUVs(this Mesh mesh, int channel, System.Collections.Generic.List<Vector2> uvs)
        {
            if (mesh == null || uvs == null) return;
            var il = new Il2CppSystem.Collections.Generic.List<Vector2>(uvs.Count);
            for (int i = 0; i < uvs.Count; i++) il.Add(uvs[i]);
            mesh.SetUVs(channel, il);
        }

        public static void SetUVs(this Mesh mesh, int channel, System.Collections.Generic.List<Vector4> uvs)
        {
            if (mesh == null || uvs == null) return;
            var il = new Il2CppSystem.Collections.Generic.List<Vector4>(uvs.Count);
            for (int i = 0; i < uvs.Count; i++) il.Add(uvs[i]);
            mesh.SetUVs(channel, il);
        }

        public static void GetColors(this Mesh mesh, System.Collections.Generic.List<Color> results)
        {
            results.Clear();
            if (mesh == null) return;
            var arr = mesh.colors;
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void SetColors(this Mesh mesh, System.Collections.Generic.List<Color> colors)
        {
            if (mesh == null || colors == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color>(colors.Count);
            for (int i = 0; i < colors.Count; i++) arr[i] = colors[i];
            mesh.colors = arr;
        }

        public static void SetColors(this Mesh mesh, System.Collections.Generic.List<Color32> colors)
        {
            if (mesh == null || colors == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>(colors.Count);
            for (int i = 0; i < colors.Count; i++) arr[i] = colors[i];
            mesh.colors32 = arr;
        }

        public static void GetTriangles(this Mesh mesh, System.Collections.Generic.List<int> results, int submesh)
        {
            results.Clear();
            if (mesh == null) return;
            var arr = mesh.GetTriangles(submesh);
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void SetTriangles(this Mesh mesh, System.Collections.Generic.List<int> triangles, int submesh, bool calculateBounds = true)
        {
            if (mesh == null || triangles == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(triangles.Count);
            for (int i = 0; i < triangles.Count; i++) arr[i] = triangles[i];
            mesh.SetTriangles(arr, submesh, calculateBounds);
        }

        public static void GetSharedMaterials(this Renderer renderer, System.Collections.Generic.List<Material> results)
        {
            results.Clear();
            if (renderer == null) return;
            var arr = renderer.sharedMaterials;
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void GetMaterials(this Renderer renderer, System.Collections.Generic.List<Material> results)
        {
            results.Clear();
            if (renderer == null) return;
            var arr = renderer.materials;
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++) results.Add(arr[i]);
        }

        public static void SetData<T>(this ComputeBuffer cb, T[] data) where T : unmanaged
        {
            if (cb == null || data == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<T>(data);
            cb.SetData(arr.Cast<Il2CppSystem.Array>());
        }

        public static void SetData<T>(this GraphicsBuffer gb, T[] data) where T : unmanaged
        {
            if (gb == null || data == null) return;
            var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<T>(data);
            gb.SetData(arr.Cast<Il2CppSystem.Array>());
        }

        public static void SetActiveVertexStreams(this ParticleSystemRenderer psr, System.Collections.Generic.List<ParticleSystemVertexStream> streams)
        {
            if (!psr || streams == null) return;
            if (_hasSetVertexStreams < 0)
                _hasSetVertexStreams = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.ParticleSystemRenderer::SetActiveVertexStreams_Injected") != System.IntPtr.Zero ? 1 : 0;
            if (_hasSetVertexStreams == 0) return;

            System.IntPtr nativeSelf = Object.MarshalledUnityObject.MarshalNotNull(psr);
            if (nativeSelf == System.IntPtr.Zero) return;

            int n = streams.Count;
            if (n == 0)
            {
                var empty = new Bindings.BlittableListWrapper
                {
                    arrayWrapper = new Bindings.MarshalledArray
                    {
                        data = System.IntPtr.Zero,
                        size = 0,
                        capacity = 0,
                        dataOwner = Bindings.MarshalledArray.DataOwner.Empty
                    }
                };
                ParticleSystemRenderer.SetActiveVertexStreams_Injected(nativeSelf, ref empty);
                return;
            }

            int[] buf = new int[n];
            for (int i = 0; i < n; i++) buf[i] = (int)streams[i];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(buf, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                System.IntPtr ptr = handle.AddrOfPinnedObject();
                var wrapper = new Bindings.BlittableListWrapper
                {
                    arrayWrapper = new Bindings.MarshalledArray
                    {
                        data = ptr,
                        size = n,
                        capacity = n,
                        dataOwner = Bindings.MarshalledArray.DataOwner.PinnedBuffer
                    }
                };
                try
                {
                    ParticleSystemRenderer.SetActiveVertexStreams_Injected(nativeSelf, ref wrapper);
                }
                finally
                {
                    if (wrapper.arrayWrapper.data != System.IntPtr.Zero && wrapper.arrayWrapper.data != ptr)
                        wrapper.arrayWrapper.Free();
                }
            }
            finally
            {
                handle.Free();
            }
        }
    }
}

internal static class Gfl2Ref
{
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool Same(object a, object b)
    {
        if (object.ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        if (a is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ia && b is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase ib)
            return ia.Pointer == ib.Pointer;
        return false;
    }
}

// Trap #26: Unity 6000.5 Il2CppInterop generates rebuilt bool-returning ICall delegates without
// [return: MarshalAs(UnmanagedType.I1)], so CoreCLR P/Invoke reads 4-byte Win32 BOOL (EAX) instead
// of 1-byte C++ bool (AL). Non-zero upper garbage bytes in EAX turn false into true!
internal static class Gfl2Bool
{
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte Bool0Delegate();
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte BoolPtrDelegate(System.IntPtr self);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte BoolIntDelegate(int arg);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte BoolPtrByteDelegate(System.IntPtr self, byte arg);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeSpanWrapper { public System.IntPtr begin; public int length; }
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte BoolPtrSpanDelegate(System.IntPtr self, ref NativeSpanWrapper span);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte NavMeshRaycastDelegate(ref UnityEngine.Vector3 src, ref UnityEngine.Vector3 dst, out UnityEngine.AI.NavMeshHit hit, int areaMask);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte CheckCapsuleDelegate(ref UnityEngine.PhysicsScene scene, ref UnityEngine.Vector3 start, ref UnityEngine.Vector3 end, float radius, int layerMask, UnityEngine.QueryTriggerInteraction queryTriggerInteraction);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte ReadbackBoolDelegate(ref UnityEngine.Rendering.AsyncGPUReadbackRequest req);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte Tex3DSetPixelDataDelegate(System.IntPtr self, System.IntPtr data, int mipLevel, int elementSize, int dataArraySize, int sourceDataStartIndex);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte Tex2DLoadRawPtrDelegate(System.IntPtr self, System.IntPtr data, ulong size);
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate byte Tex2DLoadRawSpanDelegate(System.IntPtr self, ref NativeSpanWrapper data);

    private static T Resolve<T>(string icall) where T : System.Delegate
    {
        System.IntPtr ptr = Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(icall);
        return ptr != System.IntPtr.Zero ? System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<T>(ptr) : null;
    }

    private static readonly BoolPtrDelegate _camStereo = Resolve<BoolPtrDelegate>("UnityEngine.Camera::get_stereoEnabled_Injected");
    private static readonly BoolPtrDelegate _camMsaa = Resolve<BoolPtrDelegate>("UnityEngine.Camera::get_allowMSAA_Injected");
    private static readonly Bool0Delegate _audioPause = Resolve<Bool0Delegate>("UnityEngine.AudioListener::get_pause");
    private static readonly Bool0Delegate _lightsTemp = Resolve<Bool0Delegate>("UnityEngine.Rendering.GraphicsSettings::get_lightsUseColorTemperature");
    private static readonly BoolIntDelegate _hasAlpha = Resolve<BoolIntDelegate>("UnityEngine.Experimental.Rendering.GraphicsFormatUtility::HasAlphaChannel");
    private static readonly BoolPtrDelegate _rtUseMips = Resolve<BoolPtrDelegate>("UnityEngine.RenderTexture::get_useMipMap_Injected");
    private static readonly BoolPtrDelegate _rtAutoMips = Resolve<BoolPtrDelegate>("UnityEngine.RenderTexture::get_autoGenerateMips_Injected");
    private static readonly BoolPtrSpanDelegate _matPassEnabled = Resolve<BoolPtrSpanDelegate>("UnityEngine.Material::GetShaderPassEnabled_Injected");
    private static readonly NavMeshRaycastDelegate _navRaycast = Resolve<NavMeshRaycastDelegate>("UnityEngine.AI.NavMesh::Raycast_Injected");
    private static readonly CheckCapsuleDelegate _checkCapsule = Resolve<CheckCapsuleDelegate>("UnityEngine.Physics::CheckCapsule_Internal_Injected");
    private static readonly BoolPtrDelegate _rendAllowOcc = Resolve<BoolPtrDelegate>("UnityEngine.Renderer::get_allowOcclusionWhenDynamic_Injected");
    private static readonly BoolPtrDelegate _meshHasWeights = Resolve<BoolPtrDelegate>("UnityEngine.Mesh::HasBoneWeights_Injected");
    private static readonly BoolPtrDelegate _rendHasMpb = Resolve<BoolPtrDelegate>("UnityEngine.Renderer::HasPropertyBlock_Injected");
    private static readonly BoolPtrDelegate _mpbIsEmpty = Resolve<BoolPtrDelegate>("UnityEngine.MaterialPropertyBlock::get_isEmpty_Injected");
    private static readonly BoolPtrDelegate _smrSkinnedMv = Resolve<BoolPtrDelegate>("UnityEngine.SkinnedMeshRenderer::get_skinnedMotionVectors_Injected");
    private static readonly BoolPtrDelegate _animInit = Resolve<BoolPtrDelegate>("UnityEngine.Animator::get_isInitialized_Injected");
    private static readonly BoolPtrByteDelegate _psIsAlive = Resolve<BoolPtrByteDelegate>("UnityEngine.ParticleSystem::IsAlive_Injected");
    private static readonly BoolPtrSpanDelegate _bundleContains = Resolve<BoolPtrSpanDelegate>("UnityEngine.AssetBundle::Contains_Injected");
    private static readonly ReadbackBoolDelegate _readbackHasError = Resolve<ReadbackBoolDelegate>("UnityEngine.Rendering.AsyncGPUReadbackRequest::HasError");
    private static readonly ReadbackBoolDelegate _readbackIsDone = Resolve<ReadbackBoolDelegate>("UnityEngine.Rendering.AsyncGPUReadbackRequest::IsDone");
    private static readonly Tex3DSetPixelDataDelegate _tex3DSetPixelData = Resolve<Tex3DSetPixelDataDelegate>("UnityEngine.Texture3D::SetPixelDataImpl_Injected");
    private static readonly Tex2DLoadRawPtrDelegate _tex2DLoadRawPtr = Resolve<Tex2DLoadRawPtrDelegate>("UnityEngine.Texture2D::LoadRawTextureDataImpl_Injected");
    private static readonly Tex2DLoadRawSpanDelegate _tex2DLoadRawSpan = Resolve<Tex2DLoadRawSpanDelegate>("UnityEngine.Texture2D::LoadRawTextureDataImplArray_Injected");
    private static readonly Bool0Delegate _usesReversedZ = Resolve<Bool0Delegate>("UnityEngine.SystemInfo::UsesReversedZBuffer");
    private static readonly Bool0Delegate _uvStartsAtTop = Resolve<Bool0Delegate>("UnityEngine.SystemInfo::GetGraphicsUVStartsAtTop");
    private static readonly Bool0Delegate _supportsAsyncReadback = Resolve<Bool0Delegate>("UnityEngine.SystemInfo::SupportsAsyncGPUReadback");
    private static readonly BoolIntDelegate _supportsRandomWrite = Resolve<BoolIntDelegate>("UnityEngine.SystemInfo::SupportsRandomWriteOnRenderTextureFormatNative");

    private static bool CallPtr(BoolPtrDelegate fn, UnityEngine.Object obj, bool fallback)
    {
        if (obj == null) return false;
        if (fn == null) return fallback;
        System.IntPtr native = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(obj);
        return native != System.IntPtr.Zero && fn(native) != 0;
    }

    private static bool CallPtrSpan(BoolPtrSpanDelegate fn, UnityEngine.Object obj, string text)
    {
        if (obj == null || fn == null) return false;
        System.IntPtr native = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(obj);
        if (native == System.IntPtr.Zero) return false;
        if (string.IsNullOrEmpty(text))
        {
            NativeSpanWrapper empty = default;
            return fn(native, ref empty) != 0;
        }
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(text, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            var span = new NativeSpanWrapper { begin = handle.AddrOfPinnedObject(), length = text.Length };
            return fn(native, ref span) != 0;
        }
        finally { handle.Free(); }
    }

    internal static bool CameraStereoEnabled(UnityEngine.Camera cam) => CallPtr(_camStereo, cam, false);
    internal static bool CameraAllowMSAA(UnityEngine.Camera cam) => CallPtr(_camMsaa, cam, false);
    internal static bool AudioListenerPause() => _audioPause != null && _audioPause() != 0;
    internal static bool LightsUseColorTemperature() => _lightsTemp != null && _lightsTemp() != 0;
    internal static bool HasAlphaChannel(UnityEngine.Experimental.Rendering.GraphicsFormat fmt) => _hasAlpha != null ? _hasAlpha((int)fmt) != 0 : true;
    internal static bool RenderTextureUseMipMap(UnityEngine.RenderTexture rt) => CallPtr(_rtUseMips, rt, false);
    internal static bool RenderTextureAutoGenerateMips(UnityEngine.RenderTexture rt) => CallPtr(_rtAutoMips, rt, false);
    internal static bool RendererAllowOcclusionWhenDynamic(UnityEngine.Renderer r) => CallPtr(_rendAllowOcc, r, true);
    internal static bool MeshHasBoneWeights(UnityEngine.Mesh m) => CallPtr(_meshHasWeights, m, false);
    internal static bool RendererHasPropertyBlock(UnityEngine.Renderer r) => CallPtr(_rendHasMpb, r, false);
    internal static bool SkinnedMotionVectors(UnityEngine.SkinnedMeshRenderer smr) => CallPtr(_smrSkinnedMv, smr, false);
    internal static bool AnimatorIsInitialized(UnityEngine.Animator a) => CallPtr(_animInit, a, false);
    internal static bool AssetBundleContains(UnityEngine.AssetBundle bundle, string name) => CallPtrSpan(_bundleContains, bundle, name);
    internal static bool ReadbackHasError(UnityEngine.Rendering.AsyncGPUReadbackRequest req) => _readbackHasError != null && _readbackHasError(ref req) != 0;
    internal static bool ReadbackIsDone(UnityEngine.Rendering.AsyncGPUReadbackRequest req) => _readbackIsDone != null && _readbackIsDone(ref req) != 0;

    internal static bool TryReadbackBytes(UnityEngine.Rendering.AsyncGPUReadbackRequest req, out byte[] dst, int layer = 0)
    {
        dst = null;
        if (!ReadbackIsDone(req) || ReadbackHasError(req)) return false;
        int byteLen = req.layerDataSize;
        if (byteLen <= 0) return false;
        System.IntPtr ptr = req.GetDataRaw(layer);
        if (ptr == System.IntPtr.Zero) return false;
        dst = new byte[byteLen];
        System.Runtime.InteropServices.Marshal.Copy(ptr, dst, 0, byteLen);
        return true;
    }

    internal static bool TryReadbackFloats(UnityEngine.Rendering.AsyncGPUReadbackRequest req, out float[] dst, int layer = 0)
    {
        dst = null;
        if (!ReadbackIsDone(req) || ReadbackHasError(req)) return false;
        int byteLen = req.layerDataSize;
        if (byteLen < 4) return false;
        System.IntPtr ptr = req.GetDataRaw(layer);
        if (ptr == System.IntPtr.Zero) return false;
        int count = byteLen / 4;
        dst = new float[count];
        System.Runtime.InteropServices.Marshal.Copy(ptr, dst, 0, count);
        return true;
    }

    internal static bool TryReadbackInts(UnityEngine.Rendering.AsyncGPUReadbackRequest req, out int[] dst, int layer = 0)
    {
        dst = null;
        if (!ReadbackIsDone(req) || ReadbackHasError(req)) return false;
        int byteLen = req.layerDataSize;
        if (byteLen < 4) return false;
        System.IntPtr ptr = req.GetDataRaw(layer);
        if (ptr == System.IntPtr.Zero) return false;
        int count = byteLen / 4;
        dst = new int[count];
        System.Runtime.InteropServices.Marshal.Copy(ptr, dst, 0, count);
        return true;
    }

    internal static bool TryReadbackUShorts(UnityEngine.Rendering.AsyncGPUReadbackRequest req, out ushort[] dst, int layer = 0)
    {
        dst = null;
        if (!ReadbackIsDone(req) || ReadbackHasError(req)) return false;
        int byteLen = req.layerDataSize;
        if (byteLen < 2) return false;
        System.IntPtr ptr = req.GetDataRaw(layer);
        if (ptr == System.IntPtr.Zero) return false;
        int count = byteLen / 2;
        short[] tmp = new short[count];
        System.Runtime.InteropServices.Marshal.Copy(ptr, tmp, 0, count);
        dst = new ushort[count];
        System.Buffer.BlockCopy(tmp, 0, dst, 0, count * 2);
        return true;
    }

    internal static bool Texture3DSetPixelData(UnityEngine.Texture3D tex, byte[] values, int mipLevel = 0)
    {
        if (tex == null || values == null || values.Length == 0 || _tex3DSetPixelData == null) return false;
        System.IntPtr native = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(tex);
        if (native == System.IntPtr.Zero) return false;
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(values, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            return _tex3DSetPixelData(native, handle.AddrOfPinnedObject(), mipLevel, 1, values.Length, 0) != 0;
        }
        finally { handle.Free(); }
    }

    internal static string LoadRawTextureDataRoute =>
        _tex2DLoadRawPtr != null ? "Impl_Ptr" : _tex2DLoadRawSpan != null ? "ImplArray_Span" : "ManagedFallback";

    internal static void LoadRawTextureData(UnityEngine.Texture2D tex, byte[] data)
    {
        if (tex == null || data == null || data.Length == 0) return;
        System.IntPtr native = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(tex);
        if (native == System.IntPtr.Zero) return;
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(data, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            byte ok;
            // Prefer scalar (IntPtr self, IntPtr data, ulong size) over ref ManagedSpanWrapper
            // so no stack-allocated wrapper struct crosses the P/Invoke boundary.
            if (_tex2DLoadRawPtr != null)
            {
                ok = _tex2DLoadRawPtr(native, handle.AddrOfPinnedObject(), (ulong)data.Length);
            }
            else if (_tex2DLoadRawSpan != null)
            {
                var span = new NativeSpanWrapper { begin = handle.AddrOfPinnedObject(), length = data.Length };
                ok = _tex2DLoadRawSpan(native, ref span);
            }
            else
            {
                tex.LoadRawTextureData(data);
                return;
            }
            if (ok == 0) throw new System.IO.InvalidDataException("LoadRawTextureData: insufficient raw texture bytes");
        }
        finally { handle.Free(); }
    }
    internal static bool UsesReversedZBuffer() => _usesReversedZ != null ? _usesReversedZ() != 0 : true;
    internal static bool GraphicsUVStartsAtTop() => _uvStartsAtTop != null ? _uvStartsAtTop() != 0 : true;
    // Trap #33: Unity 6000.5 strips ALL AsyncGPUReadback.Request* and CommandBuffer.RequestAsyncReadback*
    // overloads from EFT 1.3.5.1 even though SystemInfo::SupportsAsyncGPUReadback returns true.
    // Callers with sync Texture2D.ReadPixels fallbacks (e.g. RaidCameraColor) handle SPT50 directly;
    // returning false here prevents any caller from hitting stripped NotSupportedException stubs.
    internal static bool SupportsAsyncGPUReadback() => false;
    internal static bool SupportsRandomWriteOnRenderTextureFormat(UnityEngine.RenderTextureFormat fmt) => _supportsRandomWrite != null && _supportsRandomWrite((int)fmt) != 0;

    internal static bool MpbIsEmpty(UnityEngine.MaterialPropertyBlock mpb)
    {
        if (mpb == null) return true;
        if (_mpbIsEmpty == null) return true;
        System.IntPtr native = UnityEngine.MaterialPropertyBlock.BindingsMarshaller.ConvertToNative(mpb);
        return native == System.IntPtr.Zero || _mpbIsEmpty(native) != 0;
    }

    internal static bool ParticleSystemIsAlive(UnityEngine.ParticleSystem ps, bool withChildren = true)
    {
        if (ps == null) return false;
        if (_psIsAlive == null) return ps.particleCount > 0;
        System.IntPtr native = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(ps);
        return native != System.IntPtr.Zero && _psIsAlive(native, withChildren ? (byte)1 : (byte)0) != 0;
    }

    internal static bool HasMaterialGetShaderPassEnabled => _matPassEnabled != null;
    internal static bool MaterialGetShaderPassEnabled(UnityEngine.Material mat, string passName) =>
        _matPassEnabled != null ? CallPtrSpan(_matPassEnabled, mat, passName) : mat != null;

    internal static bool NavMeshRaycast(UnityEngine.Vector3 src, UnityEngine.Vector3 dst, out UnityEngine.AI.NavMeshHit hit, int areaMask)
    {
        if (_navRaycast == null) { hit = default; return false; }
        return _navRaycast(ref src, ref dst, out hit, areaMask) != 0;
    }

    internal static bool HasCheckCapsule => _checkCapsule != null;
    internal static bool CheckCapsule(UnityEngine.Vector3 start, UnityEngine.Vector3 end, float radius, int layerMask, UnityEngine.QueryTriggerInteraction queryTriggerInteraction = UnityEngine.QueryTriggerInteraction.UseGlobal)
    {
        if (_checkCapsule == null) return false;
        var scene = UnityEngine.Physics.defaultPhysicsScene;
        return _checkCapsule(ref scene, ref start, ref end, radius, layerMask, queryTriggerInteraction) != 0;
    }
}

internal static class Gfl2Cast
{
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static T As<T>(object obj) where T : class
    {
        if (obj == null) return null;
        if (obj is T direct) return direct;
        if (obj is Il2CppInterop.Runtime.InteropTypes.IIl2CppObjectBase il2 &&
            il2.Pointer != System.IntPtr.Zero &&
            Il2CppInterop.Runtime.Il2CppClassPointerStore<T>.NativeClassPtr != System.IntPtr.Zero)
            return il2.TryCast<T>();
        return null;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool Is<T>(object obj) where T : class => As<T>(obj) != null;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool Is<T>(object obj, out T result) where T : class
    {
        result = As<T>(obj);
        return result != null;
    }
}
