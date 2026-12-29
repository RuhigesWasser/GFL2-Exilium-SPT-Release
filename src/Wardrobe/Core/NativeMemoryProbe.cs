using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gfl2.Destroyer
{
    internal struct NativeMemorySnapshot
    {
        public bool HasRam;
        public uint RamLoadPercent;
        public ulong TotalPhysBytes;
        public ulong AvailPhysBytes;
        public ulong AvailPageFileBytes;

        public bool HasAdapterDesc;
        public string AdapterName;
        public uint VendorId;
        public ulong DedicatedVramBytes;
        public ulong SharedRamBytes;
        public uint AdapterFlags;
        public bool IsSoftware;
        public bool IsUmaOrIgpu;

        public bool HasDxgiVideo;
        public ulong LocalUsageBytes;
        public ulong LocalBudgetBytes;
        public ulong NonLocalUsageBytes;
        public ulong NonLocalBudgetBytes;
        public int LastDxgiHr;

        public int DedicatedVramMiB => DedicatedVramBytes > 0UL ? (int)Math.Min(int.MaxValue, DedicatedVramBytes / (1024UL * 1024UL)) : 0;
        public int SharedRamMiB => SharedRamBytes > 0UL ? (int)Math.Min(int.MaxValue, SharedRamBytes / (1024UL * 1024UL)) : 0;
        public ulong LocalHeadroomBytes => LocalBudgetBytes > LocalUsageBytes ? LocalBudgetBytes - LocalUsageBytes : 0UL;
    }

    /// <summary>
    /// Safe (no /unsafe) Windows RAM &amp; D3D11 DXGI 1.4 memory probe bound to Unity's actual active D3D11 adapter
    /// rather than enumerating adapter 0 (critical for dual-GPU laptops and UMA/iGPU devices).
    /// </summary>
    internal static class NativeMemoryProbe
    {
        private const int MaxDxgiInitAttempts = 6;
        private const float RetryIntervalSec = 1.0f;
        private const uint DxgiAdapterFlagSoftware = 2u;
        private const uint DxgiSegmentGroupLocal = 0u;
        private const uint DxgiSegmentGroupNonLocal = 1u;

        // Verified D3D11 / DXGI interface IDs (Windows SDK)
        private static readonly Guid IidD3D11DeviceChild = new Guid("1841e5c8-16b0-489b-bcc8-44cfb0d5deae");
        private static readonly Guid IidDxgiDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        private static readonly Guid IidDxgiAdapter1 = new Guid("29038f61-3839-4626-91fd-086879011a05");
        private static readonly Guid IidDxgiAdapter3 = new Guid("645967a4-1392-4310-a798-8053ce3e93fd");

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint DwLength;
            public uint DwMemoryLoad;
            public ulong UllTotalPhys;
            public ulong UllAvailPhys;
            public ulong UllTotalPageFile;
            public ulong UllAvailPageFile;
            public ulong UllTotalVirtual;
            public ulong UllAvailVirtual;
            public ulong UllAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DxgiAdapterDesc1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
            public uint VendorId;
            public uint DeviceId;
            public uint SubSysId;
            public uint Revision;
            public UIntPtr DedicatedVideoMemory;
            public UIntPtr DedicatedSystemMemory;
            public UIntPtr SharedSystemMemory;
            public ulong AdapterLuid;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DxgiQueryVideoMemoryInfo
        {
            public ulong Budget;
            public ulong CurrentUsage;
            public ulong AvailableForReservation;
            public ulong CurrentReservation;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetDeviceDelegate(IntPtr deviceChild, out IntPtr device);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetAdapterDelegate(IntPtr dxgiDevice, out IntPtr adapter);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetDesc1Delegate(IntPtr adapter1, out DxgiAdapterDesc1 desc);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryVideoMemoryInfoDelegate(IntPtr adapter3, uint nodeIndex, uint memorySegmentGroup, out DxgiQueryVideoMemoryInfo info);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

        private static readonly object Sync = new object();
        private static bool _disposed;
        private static bool _dxgiTerminal;
        private static int _dxgiInitAttempts;
        private static float _nextDxgiRetryAt = -10f;
        private static bool _ramFailed;

        private static bool _hasAdapterDesc;
        private static string _adapterName = "";
        private static uint _vendorId;
        private static ulong _dedicatedVramBytes;
        private static ulong _sharedRamBytes;
        private static uint _adapterFlags;
        private static bool _isSoftware;
        private static bool _isUmaOrIgpu;

        private static IntPtr _adapter3;
        private static QueryVideoMemoryInfoDelegate _queryVideoMemoryInfo;
        private static string _dxgiStatus = "uninitialized";
        private static int _lastDxgiHr;

        internal static bool HasAdapterDesc { get { lock (Sync) return _hasAdapterDesc; } }
        internal static bool HasDxgiQuery { get { lock (Sync) return _adapter3 != IntPtr.Zero; } }
        internal static string DxgiStatus { get { lock (Sync) return _dxgiStatus; } }
        internal static string AdapterName { get { lock (Sync) return _adapterName; } }
        internal static bool IsSoftware { get { lock (Sync) return _isSoftware; } }
        internal static bool IsUmaOrIgpu { get { lock (Sync) return _isUmaOrIgpu; } }
        internal static int DedicatedVramMiB { get { lock (Sync) return _dedicatedVramBytes > 0UL ? (int)Math.Min(int.MaxValue, _dedicatedVramBytes / (1024UL * 1024UL)) : 0; } }

        private static bool IsWindowsPlatform()
        {
            var p = Application.platform;
            return p == RuntimePlatform.WindowsPlayer || p == RuntimePlatform.WindowsEditor || p == RuntimePlatform.WindowsServer;
        }

        private static T ReadVTableDelegate<T>(IntPtr comPtr, int slot) where T : class
        {
            IntPtr vtable = Marshal.ReadIntPtr(comPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
        }

        private static void SafeRelease(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
            {
                try { Marshal.Release(ptr); }
                catch { }
                ptr = IntPtr.Zero;
            }
        }

        /// <summary>
        /// Must be called on the Unity main thread (creates a temporary 1x1 Texture2D to obtain Unity's D3D11 SRV).
        /// Returns true if adapter description was newly obtained during this call.
        /// </summary>
        internal static bool EnsureInitializedOnMainThread(bool allowRetryThrottle = true)
        {
            if (!IsWindowsPlatform())
            {
                lock (Sync)
                {
                    _dxgiTerminal = true;
                    _dxgiStatus = "non-windows";
                }
                return false;
            }

            lock (Sync)
            {
                if (_disposed || _hasAdapterDesc || _dxgiTerminal) return false;
                float now = Time.realtimeSinceStartup;
                if (allowRetryThrottle && _dxgiInitAttempts > 0 && now < _nextDxgiRetryAt) return false;
                if (_dxgiInitAttempts >= MaxDxgiInitAttempts)
                {
                    _dxgiTerminal = true;
                    _dxgiStatus = "retry-exhausted";
                    return false;
                }
                _dxgiInitAttempts++;
                _nextDxgiRetryAt = now + RetryIntervalSec;
            }

            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
            {
                lock (Sync)
                {
                    _dxgiTerminal = true;
                    _dxgiStatus = "non-d3d11:" + SystemInfo.graphicsDeviceType;
                }
                return false;
            }

            Texture2D probeTex = null;
            IntPtr devChild = IntPtr.Zero;
            IntPtr dev = IntPtr.Zero;
            IntPtr dxgiDev = IntPtr.Zero;
            IntPtr adapter = IntPtr.Zero;
            IntPtr adapter1 = IntPtr.Zero;
            IntPtr adapter3 = IntPtr.Zero;
            try
            {
                probeTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, true)
                {
                    name = "Gfl2_DxgiProbe1x1",
                    hideFlags = HideFlags.HideAndDontSave
                };
                probeTex.SetPixel(0, 0, Color.black);
                probeTex.Apply(false, false);

                IntPtr srv = probeTex.GetNativeTexturePtr();
                if (srv == IntPtr.Zero)
                {
                    lock (Sync) { _dxgiStatus = "null-srv"; }
                    return false;
                }

                // Always validate via QueryInterface before indexing any COM vtable.
                Guid iidDc = IidD3D11DeviceChild;
                int hr = Marshal.QueryInterface(srv, ref iidDc, out devChild);
                if (hr != 0 || devChild == IntPtr.Zero)
                {
                    lock (Sync) { _dxgiStatus = "qi-devchild-0x" + hr.ToString("X8"); _lastDxgiHr = hr; }
                    return false;
                }

                var getDevice = ReadVTableDelegate<GetDeviceDelegate>(devChild, 3);
                getDevice(devChild, out dev);
                if (dev == IntPtr.Zero)
                {
                    lock (Sync) { _dxgiStatus = "null-device"; }
                    return false;
                }

                Guid iidDxgiDev = IidDxgiDevice;
                hr = Marshal.QueryInterface(dev, ref iidDxgiDev, out dxgiDev);
                if (hr != 0 || dxgiDev == IntPtr.Zero)
                {
                    lock (Sync) { _dxgiStatus = "qi-dxgidev-0x" + hr.ToString("X8"); _lastDxgiHr = hr; }
                    return false;
                }

                var getAdapter = ReadVTableDelegate<GetAdapterDelegate>(dxgiDev, 7);
                hr = getAdapter(dxgiDev, out adapter);
                if (hr != 0 || adapter == IntPtr.Zero)
                {
                    lock (Sync) { _dxgiStatus = "getadapter-0x" + hr.ToString("X8"); _lastDxgiHr = hr; }
                    return false;
                }

                Guid iidAdapter1 = IidDxgiAdapter1;
                hr = Marshal.QueryInterface(adapter, ref iidAdapter1, out adapter1);
                if (hr != 0 || adapter1 == IntPtr.Zero)
                {
                    lock (Sync) { _dxgiStatus = "qi-adapter1-0x" + hr.ToString("X8"); _lastDxgiHr = hr; }
                    return false;
                }

                var getDesc1 = ReadVTableDelegate<GetDesc1Delegate>(adapter1, 10);
                hr = getDesc1(adapter1, out DxgiAdapterDesc1 desc);
                if (hr != 0)
                {
                    lock (Sync) { _dxgiStatus = "getdesc1-0x" + hr.ToString("X8"); _lastDxgiHr = hr; }
                    return false;
                }

                Guid iidAdapter3 = IidDxgiAdapter3;
                int hr3 = Marshal.QueryInterface(adapter, ref iidAdapter3, out adapter3);
                QueryVideoMemoryInfoDelegate queryDel = null;
                if (hr3 == 0 && adapter3 != IntPtr.Zero)
                    queryDel = ReadVTableDelegate<QueryVideoMemoryInfoDelegate>(adapter3, 14);
                else
                    SafeRelease(ref adapter3);

                ulong ded = desc.DedicatedVideoMemory.ToUInt64();
                ulong shr = desc.SharedSystemMemory.ToUInt64();
                ulong dedMiB = ded / (1024UL * 1024UL);
                ulong shrMiB = shr / (1024UL * 1024UL);
                bool isSw = (desc.Flags & DxgiAdapterFlagSoftware) != 0u;
                bool isUma = !isSw && dedMiB <= 1024UL && shrMiB >= 2048UL;
                string name = (desc.Description ?? string.Empty).Trim();

                lock (Sync)
                {
                    if (_disposed)
                    {
                        SafeRelease(ref adapter3);
                        return false;
                    }
                    _hasAdapterDesc = true;
                    _adapterName = name;
                    _vendorId = desc.VendorId;
                    _dedicatedVramBytes = ded;
                    _sharedRamBytes = shr;
                    _adapterFlags = desc.Flags;
                    _isSoftware = isSw;
                    _isUmaOrIgpu = isUma;
                    SafeRelease(ref _adapter3);
                    _adapter3 = adapter3;
                    adapter3 = IntPtr.Zero; // ownership transferred
                    _queryVideoMemoryInfo = queryDel;
                    _dxgiStatus = _adapter3 != IntPtr.Zero ? "ok" : ("no-adapter3-0x" + hr3.ToString("X8"));
                    _lastDxgiHr = 0;
                    return true;
                }
            }
            catch (Exception ex)
            {
                lock (Sync) { _dxgiStatus = "exc:" + ex.GetType().Name; }
                return false;
            }
            finally
            {
                SafeRelease(ref adapter3);
                SafeRelease(ref adapter1);
                SafeRelease(ref adapter);
                SafeRelease(ref dxgiDev);
                SafeRelease(ref dev);
                SafeRelease(ref devChild);
                if (probeTex != null) UnityEngine.Object.Destroy(probeTex);
            }
        }

        /// <summary>
        /// Samples RAM and (if DXGI 1.4 is available) local/non-local VRAM usage on the Unity main thread.
        /// Never throws; returns true if at least one channel succeeded.
        /// </summary>
        internal static bool TrySampleOnMainThread(out NativeMemorySnapshot snap)
        {
            snap = default;
            if (!HasAdapterDesc)
                EnsureInitializedOnMainThread(true);

            bool isWin = IsWindowsPlatform();
            if (isWin && !_ramFailed)
            {
                try
                {
                    var ms = new MemoryStatusEx { DwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
                    if (GlobalMemoryStatusEx(ref ms) && ms.UllTotalPhys > 0UL)
                    {
                        snap.HasRam = true;
                        snap.RamLoadPercent = ms.DwMemoryLoad;
                        snap.TotalPhysBytes = ms.UllTotalPhys;
                        snap.AvailPhysBytes = ms.UllAvailPhys;
                        snap.AvailPageFileBytes = ms.UllAvailPageFile;
                    }
                }
                catch
                {
                    _ramFailed = true;
                }
            }

            lock (Sync)
            {
                snap.HasAdapterDesc = _hasAdapterDesc;
                snap.AdapterName = _adapterName;
                snap.VendorId = _vendorId;
                snap.DedicatedVramBytes = _dedicatedVramBytes;
                snap.SharedRamBytes = _sharedRamBytes;
                snap.AdapterFlags = _adapterFlags;
                snap.IsSoftware = _isSoftware;
                snap.IsUmaOrIgpu = _isUmaOrIgpu;
                snap.LastDxgiHr = _lastDxgiHr;

                if (!_disposed && _adapter3 != IntPtr.Zero && _queryVideoMemoryInfo != null)
                {
                    try
                    {
                        int hrLoc = _queryVideoMemoryInfo(_adapter3, 0u, DxgiSegmentGroupLocal, out var localInfo);
                        if (hrLoc == 0 && localInfo.Budget > 0UL)
                        {
                            snap.HasDxgiVideo = true;
                            snap.LocalUsageBytes = localInfo.CurrentUsage;
                            snap.LocalBudgetBytes = localInfo.Budget;
                            int hrNon = _queryVideoMemoryInfo(_adapter3, 0u, DxgiSegmentGroupNonLocal, out var nonLocalInfo);
                            if (hrNon == 0)
                            {
                                snap.NonLocalUsageBytes = nonLocalInfo.CurrentUsage;
                                snap.NonLocalBudgetBytes = nonLocalInfo.Budget;
                            }
                            _lastDxgiHr = 0;
                            snap.LastDxgiHr = 0;
                        }
                        else
                        {
                            _lastDxgiHr = hrLoc;
                            snap.LastDxgiHr = hrLoc;
                        }
                    }
                    catch
                    {
                        SafeRelease(ref _adapter3);
                        _queryVideoMemoryInfo = null;
                        _dxgiStatus = "query-exception";
                    }
                }
            }

            return snap.HasRam || snap.HasDxgiVideo || snap.HasAdapterDesc;
        }

        internal static void Dispose()
        {
            lock (Sync)
            {
                _disposed = true;
                _queryVideoMemoryInfo = null;
                SafeRelease(ref _adapter3);
            }
        }
    }
}
