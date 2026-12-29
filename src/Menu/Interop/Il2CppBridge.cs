using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Gfl2.MainMenu
{
    internal static class Il2CppBridge
    {
        internal static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            PreferredObjectCreationHandling = System.Text.Json.Serialization.JsonObjectCreationHandling.Populate,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        internal static readonly JsonSerializerOptions JsonIndentedOpts = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            PreferredObjectCreationHandling = System.Text.Json.Serialization.JsonObjectCreationHandling.Populate,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true
        };

        internal static T DeserializeJson<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonOpts);
        internal static object DeserializeJson(string json, Type type) => JsonSerializer.Deserialize(json, type, JsonOpts);
        internal static string SerializeJson<T>(T value, bool indented = false) =>
            JsonSerializer.Serialize(value, indented ? JsonIndentedOpts : JsonOpts);

        internal static bool SameObject(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a is Il2CppObjectBase ia && b is Il2CppObjectBase ib)
                return ia.Pointer == ib.Pointer;
            return false;
        }

        internal static void LoadRawBytes(Texture2D tex, byte[] data)
        {
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { tex.LoadRawTextureData(handle.AddrOfPinnedObject(), data.Length); }
            finally { handle.Free(); }
        }

        internal static void LoadCabinContact(Texture2D tex, byte[] level0)
        {
            // bridge_contact.r8 stores only mip 0. Unity checks the entire R8 chain
            // on raw upload, before Apply(true, true) regenerates the lower levels.
            int bytes = 0;
            for (int edge = tex.width; edge > 0; edge >>= 1)
                bytes += edge * edge;
            Array.Resize(ref level0, bytes);
            LoadRawBytes(tex, level0);
        }

        // Unity 6 IL2CPP strips Cubemap.ApplyImpl_Injected, while Texture2D.Apply and
        // Graphics.CopyTexture(Texture, int, Texture, int) are native unstripped methods.
        // Upload each cubemap face+mips via a temporary Texture2D and GPU-copy into the Cubemap.
        internal static Cubemap CreateCubemapFromRaw(int w, TextureFormat fmt, int mips, byte[] raw, int startOffset, int payloadLen, string name)
        {
            int faceBytes = 0;
            for (int mip = 0; mip < mips; mip++)
            {
                int mw = Mathf.Max(1, w >> mip);
                if (fmt == TextureFormat.BC6H || fmt == TextureFormat.BC7 || fmt == TextureFormat.DXT5)
                {
                    int blocks = Mathf.Max(1, (mw + 3) / 4);
                    faceBytes += blocks * blocks * 16;
                }
                else if (fmt == TextureFormat.DXT1 || fmt == TextureFormat.BC4)
                {
                    int blocks = Mathf.Max(1, (mw + 3) / 4);
                    faceBytes += blocks * blocks * 8;
                }
                else if (fmt == TextureFormat.RGBAHalf)
                    faceBytes += mw * mw * 8;
                else
                    faceBytes += mw * mw * 4;
            }
            if (faceBytes <= 0 || faceBytes * 6 > payloadLen || startOffset + faceBytes * 6 > raw.Length)
                return null;

            var gfmt = UnityEngine.Experimental.Rendering.GraphicsFormatUtility.GetGraphicsFormat(fmt, false);
            var flags = mips > 1
                ? UnityEngine.Experimental.Rendering.TextureCreationFlags.MipChain
                : UnityEngine.Experimental.Rendering.TextureCreationFlags.None;
            var cube = new Cubemap(w, gfmt, flags, mips)
            {
                name = name,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pin = GCHandle.Alloc(raw, GCHandleType.Pinned);
            try
            {
                IntPtr basePtr = pin.AddrOfPinnedObject();
                int offset = startOffset;
                for (int face = 0; face < 6; face++)
                {
                    var faceTex = new Texture2D(w, w, fmt, mips, true);
                    faceTex.LoadRawTextureData(IntPtr.Add(basePtr, offset), faceBytes);
                    faceTex.Apply(false, true);
                    Graphics.CopyTexture(faceTex, 0, cube, face);
                    UnityEngine.Object.Destroy(faceTex);
                    offset += faceBytes;
                }
            }
            catch
            {
                UnityEngine.Object.Destroy(cube);
                throw;
            }
            finally
            {
                pin.Free();
            }
            return cube;
        }

        internal static Il2CppSystem.Collections.Generic.List<T> ToIl2CppList<T>(List<T> src)
        {
            var list = new Il2CppSystem.Collections.Generic.List<T>(src.Count);
            for (int i = 0; i < src.Count; i++) list.Add(src[i]);
            return list;
        }

        internal static T LoadAsset<T>(AssetBundle bundle, string name) where T : UnityEngine.Object
        {
            if (!bundle) return null;
            var obj = bundle.LoadAsset(name, Il2CppType.Of<T>());
            return obj != null ? obj.TryCast<T>() : null;
        }

        internal static List<Shader> LoadAllShaders(AssetBundle bundle)
        {
            var result = new List<Shader>();
            if (!bundle) return result;
            var objs = bundle.LoadAllAssets(Il2CppType.Of<Shader>());
            if (objs == null) return result;
            for (int i = 0; i < objs.Length; i++)
            {
                var sh = objs[i]?.TryCast<Shader>();
                if (sh != null) result.Add(sh);
            }
            return result;
        }

        private static int _hasGetAllBundles = -1;
        private static int _hasSetVertexStreams = -1;
        private static int _hasGetVertexStreams = -1;

        internal static bool HasICall(string sig) => IL2CPP.il2cpp_resolve_icall(sig) != IntPtr.Zero;

        internal static IEnumerable<AssetBundle> TryGetAllLoadedAssetBundles()
        {
            if (_hasGetAllBundles < 0)
                _hasGetAllBundles = HasICall("UnityEngine.AssetBundle::GetAllLoadedAssetBundles_Native") ? 1 : 0;
            if (_hasGetAllBundles == 0) return Array.Empty<AssetBundle>();
            try
            {
                var arr = AssetBundle.GetAllLoadedAssetBundles_Native();
                if (arr == null) return Array.Empty<AssetBundle>();
                var list = new List<AssetBundle>(arr.Length);
                for (int i = 0; i < arr.Length; i++)
                    if (arr[i] != null) list.Add(arr[i]);
                return list;
            }
            catch
            {
                _hasGetAllBundles = 0;
                return Array.Empty<AssetBundle>();
            }
        }

        // Unity 6 IL2CPP has no Il2CppClass for enum UnityEngine.ParticleSystemVertexStream, so
        // new Il2CppSystem.Collections.Generic.List<ParticleSystemVertexStream>() throws TypeLoadException.
        // Call the native *_Injected(IntPtr _unity_self, ref BlittableListWrapper) ICalls directly.
        internal static void SetParticleVertexStreams(ParticleSystemRenderer psr, List<ParticleSystemVertexStream> streams)
        {
            if (!psr || streams == null) return;
            if (_hasSetVertexStreams < 0)
                _hasSetVertexStreams = HasICall("UnityEngine.ParticleSystemRenderer::SetActiveVertexStreams_Injected") ? 1 : 0;
            if (_hasSetVertexStreams == 0) return;

            IntPtr nativeSelf = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(psr);
            if (nativeSelf == IntPtr.Zero) return;

            int n = streams.Count;
            if (n == 0)
            {
                var empty = new UnityEngine.Bindings.BlittableListWrapper
                {
                    arrayWrapper = new UnityEngine.Bindings.MarshalledArray
                    {
                        data = IntPtr.Zero,
                        size = 0,
                        capacity = 0,
                        dataOwner = UnityEngine.Bindings.MarshalledArray.DataOwner.Empty
                    }
                };
                ParticleSystemRenderer.SetActiveVertexStreams_Injected(nativeSelf, ref empty);
                return;
            }

            int[] buf = new int[n];
            for (int i = 0; i < n; i++) buf[i] = (int)streams[i];
            var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                IntPtr ptr = handle.AddrOfPinnedObject();
                var wrapper = new UnityEngine.Bindings.BlittableListWrapper
                {
                    arrayWrapper = new UnityEngine.Bindings.MarshalledArray
                    {
                        data = ptr,
                        size = n,
                        capacity = n,
                        dataOwner = UnityEngine.Bindings.MarshalledArray.DataOwner.PinnedBuffer
                    }
                };
                try
                {
                    ParticleSystemRenderer.SetActiveVertexStreams_Injected(nativeSelf, ref wrapper);
                }
                finally
                {
                    if (wrapper.arrayWrapper.data != IntPtr.Zero && wrapper.arrayWrapper.data != ptr)
                        wrapper.arrayWrapper.Free();
                }
            }
            finally
            {
                handle.Free();
            }
        }

        internal static void GetParticleVertexStreams(ParticleSystemRenderer psr, List<ParticleSystemVertexStream> dst)
        {
            if (dst == null) return;
            dst.Clear();
            if (!psr) return;
            if (_hasGetVertexStreams < 0)
                _hasGetVertexStreams = HasICall("UnityEngine.ParticleSystemRenderer::GetActiveVertexStreams_Injected") ? 1 : 0;
            if (_hasGetVertexStreams == 0) return;

            IntPtr nativeSelf = UnityEngine.Object.MarshalledUnityObject.MarshalNotNull(psr);
            if (nativeSelf == IntPtr.Zero) return;

            int count = 0;
            try { count = psr.activeVertexStreamsCount; } catch { count = 0; }
            int cap = Math.Max(64, count);
            int[] buf = new int[cap];
            var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                IntPtr ptr = handle.AddrOfPinnedObject();
                var wrapper = new UnityEngine.Bindings.BlittableListWrapper
                {
                    arrayWrapper = new UnityEngine.Bindings.MarshalledArray
                    {
                        data = ptr,
                        size = 0,
                        capacity = cap,
                        dataOwner = UnityEngine.Bindings.MarshalledArray.DataOwner.PinnedBuffer
                    }
                };
                try
                {
                    ParticleSystemRenderer.GetActiveVertexStreams_Injected(nativeSelf, ref wrapper);
                    int outCount = wrapper.arrayWrapper.size;
                    if (outCount > 0 && wrapper.arrayWrapper.data != IntPtr.Zero)
                    {
                        if (wrapper.arrayWrapper.data == ptr)
                        {
                            int take = Math.Min(outCount, buf.Length);
                            for (int i = 0; i < take; i++) dst.Add((ParticleSystemVertexStream)buf[i]);
                        }
                        else
                        {
                            int[] tmp = new int[outCount];
                            Marshal.Copy(wrapper.arrayWrapper.data, tmp, 0, outCount);
                            for (int i = 0; i < outCount; i++) dst.Add((ParticleSystemVertexStream)tmp[i]);
                        }
                    }
                }
                finally
                {
                    if (wrapper.arrayWrapper.data != IntPtr.Zero && wrapper.arrayWrapper.data != ptr)
                        wrapper.arrayWrapper.Free();
                }
            }
            finally
            {
                handle.Free();
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte Bool0Delegate();
        private static readonly Bool0Delegate _usesReversedZ = ResolveBool0("UnityEngine.SystemInfo::UsesReversedZBuffer");
        private static Bool0Delegate ResolveBool0(string icall)
        {
            IntPtr ptr = IL2CPP.il2cpp_resolve_icall(icall);
            return ptr != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<Bool0Delegate>(ptr) : null;
        }
        internal static bool UsesReversedZBuffer() => _usesReversedZ != null ? _usesReversedZ() != 0 : true;

        internal static void RegisterTypes()
        {
            ClassInjector.RegisterTypeInIl2Cpp<PluginHost>();
            ClassInjector.RegisterTypeInIl2Cpp<PlateSpace>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeCameraLightingGuard>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeSceneStage>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgePlanarReflection>();
            ClassInjector.RegisterTypeInIl2Cpp<SchemeADeckHud>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeWatchPortrait>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeMailSegments>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeReliefScope>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeSweep>();

            // Register with default options so Il2CppInterop auto-discovers all implemented
            // IL2CPP interfaces including base interfaces like IEventSystemHandler.
            // Passing manual RegisterTypeOptions.Interfaces without IEventSystemHandler causes
            // ExecuteEvents.GetEventList (`component as IEventSystemHandler`) to return null!
            ClassInjector.RegisterTypeInIl2Cpp<BridgeChartGraphic>();
            ClassInjector.RegisterTypeInIl2Cpp<OpticalButton>();
            ClassInjector.RegisterTypeInIl2Cpp<MarketLegend>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeInk>();
            ClassInjector.RegisterTypeInIl2Cpp<BridgeWatchKey>();
            ClassInjector.RegisterTypeInIl2Cpp<DutyScrollHandle>();
        }
    }
}

namespace Gfl2.MainMenu
{
    internal static class MainMenuCast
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
    }
}
