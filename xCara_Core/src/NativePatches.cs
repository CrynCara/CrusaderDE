// Shared helpers for native byte patches (xCara Core).
//
// Audited for CrusaderDE.dll SHA-256 FBCB9319…2831E2 (game 2.8.0.2, build 24816905) only. Core checks the DLL hash once
// when CrusaderDE.dll is loaded (ImageVerified); every native site of Core and of the chains requires it. Every site is
// registered in APIShared's NativeSiteRegistry (exclusive, with the SHA-256 of the expected original bytes) BEFORE anything
// is written, and compared byte by byte with live memory. Any mismatch means: nothing is written (fail closed).
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace xCara.Core
{
    public static class NativePatches
    {
        public const string AuditedDllSha256 = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetModuleFileNameW(IntPtr module, StringBuilder fileName, uint size);

        /// <summary>CrusaderDE.dll is the audited build (set by Core when the library is loaded).</summary>
        public static bool ImageVerified { get; private set; }
        /// <summary>Base address of CrusaderDE.dll (0 until loaded).</summary>
        public static IntPtr Module { get; private set; }

        private static readonly object _hashGate = new object();
        private static string _hashResult;   // "" = verified, otherwise the refusal; null = not checked yet

        /// <summary>DLL identity (SHA-256 of the module file == audited build), computed once per process.</summary>
        public static bool TryVerifyImage(IntPtr module, out string refusal)
        {
            lock (_hashGate)
            {
                if (_hashResult == null)
                {
                    string path = module == IntPtr.Zero ? null : GetModulePath(module);
                    if (path == null || !File.Exists(path)) { refusal = "path of CrusaderDE.dll not found."; return false; }
                    string hash = Sha256Hex(File.ReadAllBytes(path));
                    _hashResult = string.Equals(hash, AuditedDllSha256, StringComparison.OrdinalIgnoreCase) ? string.Empty
                        : $"CrusaderDE.dll has SHA-256 {hash}, only {AuditedDllSha256} is audited (other game build).";
                    if (_hashResult.Length == 0) { ImageVerified = true; Module = module; }
                }
                refusal = _hashResult.Length == 0 ? null : _hashResult;
                return _hashResult.Length == 0;
            }
        }

        public static string GetModulePath(IntPtr module)
        {
            var sb = new StringBuilder(1024);
            uint n = GetModuleFileNameW(module, sb, (uint)sb.Capacity);
            return n == 0 ? null : sb.ToString();
        }

        public static byte[] Read(long address, int length)
        {
            var b = new byte[length];
            Marshal.Copy(new IntPtr(address), b, 0, length);
            return b;
        }

        public static void Write(long address, byte[] data)
        {
            var p = new IntPtr(address);
            var size = new UIntPtr((uint)data.Length);
            if (!VirtualProtect(p, size, 0x40 /* PAGE_EXECUTE_READWRITE */, out uint old))
                throw new InvalidOperationException($"VirtualProtect failed (error {Marshal.GetLastWin32Error()}).");
            try { Marshal.Copy(data, 0, p, data.Length); }
            finally
            {
                VirtualProtect(p, size, old, out _);
                FlushInstructionCache(GetCurrentProcess(), p, size);
            }
        }

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                var sb = new StringBuilder(h.Length * 2);
                foreach (byte x in h) sb.Append(x.ToString("X2"));
                return sb.ToString();
            }
        }

        public static bool Equal(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        public static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", " ");

        public static byte[] FromHex(string s)
        {
            string[] parts = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var b = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++) b[i] = Convert.ToByte(parts[i], 16);
            return b;
        }
    }
}
