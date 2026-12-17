using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.Rendering;

namespace xCara.SpeedAndInputDE
{
    public enum ReflexMode { Off, On, Boost }

    /// <summary>NVIDIA Reflex through NVAPI, for this process and its Direct3D 11 device only. Nothing is written to the driver profile.</summary>
    public static unsafe class Reflex
    {
        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr Query(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FnInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FnDevPtr(IntPtr device, IntPtr arg);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FnDev(IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void FnGetDevice(IntPtr self, out IntPtr device);

        // NV_SET_SLEEP_MODE_PARAMS_V1: 44 bytes
        [StructLayout(LayoutKind.Sequential, Size = 44)]
        private struct SleepMode { public uint Version; public byte LowLatency; public byte Boost; public uint MinIntervalUs; public byte UseMarkers; }

        private struct Marker { }

        private static IntPtr _device;
        private static FnDevPtr _setMode, _getStatus;
        private static FnDev _sleep;
        private static bool _installed;
        private static volatile bool _active;
        public static string Status { get; private set; } = "off";

        public static void Set(ReflexMode mode)
        {
            try
            {
                if (mode == ReflexMode.Off && _device == IntPtr.Zero) { Status = "off"; return; }
                if (!Init()) return;
                var p = new SleepMode { Version = 44u | (1u << 16), LowLatency = (byte)(mode == ReflexMode.Off ? 0 : 1), Boost = (byte)(mode == ReflexMode.Boost ? 1 : 0) };
                int r = _setMode(_device, (IntPtr)(&p));
                if (r != 0) { _active = false; Status = "not available (NVAPI " + r + ")"; return; }
                if (!_installed) { InsertSleep(); _installed = true; }
                _active = mode != ReflexMode.Off;
                Status = mode.ToString().ToLowerInvariant() + (Confirmed(out bool on) ? (on ? ", confirmed by the driver" : ", driver reports off") : "");
            }
            catch (Exception e) { _active = false; Status = "not available (" + e.GetType().Name + ")"; }
        }

        /// <summary>Asks the driver whether the low latency mode is on.</summary>
        public static bool Confirmed(out bool on)
        {
            on = false;
            if (_getStatus == null || _device == IntPtr.Zero) return false;
            byte* b = stackalloc byte[136];
            for (int i = 0; i < 136; i++) b[i] = 0;
            *(uint*)b = 136u | (1u << 16);
            if (_getStatus(_device, (IntPtr)b) != 0) return false;
            on = b[4] != 0;
            return true;
        }

        private static T Fn<T>(uint id) where T : class
        {
            IntPtr p = Query(id);
            return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        private static bool Init()
        {
            if (_device != IntPtr.Zero) return true;
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) { Status = "not available (no Direct3D 11)"; return false; }
            var init = Fn<FnInit>(0x0150E828);
            _setMode = Fn<FnDevPtr>(0xAC1CA9E0); _getStatus = Fn<FnDevPtr>(0xAEF96CA1); _sleep = Fn<FnDev>(0x852CD1D2);
            if (init == null || _setMode == null || _sleep == null || init() != 0) { Status = "not available (driver)"; return false; }
            IntPtr tex = Texture2D.whiteTexture.GetNativeTexturePtr();
            if (tex == IntPtr.Zero) { Status = "not available (no texture)"; return false; }
            IntPtr getDevice = Marshal.ReadIntPtr(Marshal.ReadIntPtr(tex), 3 * IntPtr.Size); // ID3D11DeviceChild::GetDevice
            ((FnGetDevice)Marshal.GetDelegateForFunctionPointer(getDevice, typeof(FnGetDevice)))(tex, out _device); // reference kept until the game ends
            return _device != IntPtr.Zero;
        }

        // Reflex waits here, before Unity reads the mouse of the frame.
        private static void InsertSleep()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var list = new List<PlayerLoopSystem>(loop.subSystemList);
            int i = list.FindIndex(s => s.type == typeof(UnityEngine.PlayerLoop.EarlyUpdate));
            list.Insert(i < 0 ? 0 : i, new PlayerLoopSystem { type = typeof(Marker), updateDelegate = BeforeFrame });
            loop.subSystemList = list.ToArray();
            PlayerLoop.SetPlayerLoop(loop);
        }

        private static void BeforeFrame()
        {
            if (!_active || !Application.isFocused) return;
            if (_sleep(_device) != 0) { _active = false; Status = "stopped (driver error)"; InputPart.Log.LogWarning("Reflex stopped: driver error."); }
        }
    }
}
