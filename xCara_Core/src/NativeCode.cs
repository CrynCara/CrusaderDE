// Native code helpers for stubs near CrusaderDE.dll (CALL rel32 needs the stub within ±2 GB of the call site).
using System;
using System.Runtime.InteropServices;

namespace xCara.Core
{
    public static unsafe class NativeCode
    {
        [DllImport("kernel32", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32", EntryPoint = "VirtualProtect", SetLastError = true)]
        private static extern bool VirtualProtectImpl(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")]
        private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryInfo info, UIntPtr length);

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State, Protect, Type;
        }

        public const int CallLength = 5;

        public static bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect) =>
            VirtualProtectImpl(address, size, newProtect, out oldProtect);

        /// <summary>Target of a CALL rel32 at <paramref name="site"/> (bytes read from there), -1 if it is no CALL.</summary>
        public static long CallTarget(long site, byte[] bytes)
        {
            if (bytes == null || bytes.Length != CallLength || bytes[0] != 0xE8) return -1;
            int rel = bytes[1] | bytes[2] << 8 | bytes[3] << 16 | bytes[4] << 24;
            return site + CallLength + rel;
        }

        /// <summary>Reservation within ±2 GB of the module (CALL rel32 from call sites around 0x137000..0x13A700):
        /// free regions above the module, then below, in 64 KB steps.</summary>
        public static IntPtr AllocNear(long image, int size, out string reason)
        {
            reason = string.Empty;
            const long Granularity = 0x10000, Reach = 0x7FF00000L - 0x200000L;
            int sizeOfImage = *(int*)(image + *(int*)(image + 0x3C) + 0x50);
            long low = Math.Max(Granularity, image + 0x13A700 - Reach), high = image + 0x137000 + Reach - size;
            long start = (image + sizeOfImage + Granularity - 1) & ~(Granularity - 1);
            foreach (bool up in new[] { true, false })
            {
                long a = up ? start : ((image - size) & ~(Granularity - 1));
                int guard = 0;
                while (a >= low && a <= high && guard++ < 100000)
                {
                    if (VirtualQuery((IntPtr)a, out MemoryInfo mi, (UIntPtr)Marshal.SizeOf(typeof(MemoryInfo))) == UIntPtr.Zero) break;
                    long regionBase = mi.BaseAddress.ToInt64(), regionSize = mi.RegionSize.ToInt64();
                    if (mi.State == 0x10000 /* MEM_FREE */)
                    {
                        long candidate = up ? ((a + Granularity - 1) & ~(Granularity - 1)) : a;
                        if (candidate + size <= regionBase + regionSize && candidate >= regionBase)
                        {
                            IntPtr p = VirtualAlloc((IntPtr)candidate, new UIntPtr((uint)size), 0x3000, 0x04);
                            if (p != IntPtr.Zero) return p;
                        }
                        if (!up && regionSize >= size)
                        {
                            long top = ((regionBase + regionSize - size) & ~(Granularity - 1));
                            if (top >= regionBase && top >= low)
                            {
                                IntPtr p = VirtualAlloc((IntPtr)top, new UIntPtr((uint)size), 0x3000, 0x04);
                                if (p != IntPtr.Zero) return p;
                            }
                        }
                    }
                    a = up ? ((regionBase + regionSize + Granularity - 1) & ~(Granularity - 1)) : ((regionBase - Granularity) & ~(Granularity - 1));
                }
            }
            reason = "VirtualQuery/VirtualAlloc found no free region.";
            return IntPtr.Zero;
        }
    }
}
