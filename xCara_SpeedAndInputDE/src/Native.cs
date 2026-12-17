// Native call-site redirection in CrusaderDE.dll (build 24816905 only; every site is byte-checked first, otherwise nothing is changed).
// The replacement for the frame start is pure machine code, no managed callback.
//
// A site is a "call rel32" inside DLL_RunTick. It is redirected to a small stub near the DLL:
//     cmp byte ptr [flag], 0
//     jne  alt
//     jmp  qword ptr [orig]        ; flag clear: original function
// alt: ret                          ; flag set: nothing ...
//  or  jmp  qword ptr [altptr]      ; ... or a replacement
// With every flag 0 the game runs exactly its original code.
using System;
using System.Runtime.InteropServices;

namespace xCara.SpeedAndInputDE
{
    internal static unsafe class Native
    {
        private static byte* _dll, _page;
        private static int _flags, _stubs;
        internal static byte* Dll => _dll;

        internal static bool Init()
        {
            if (_dll != null) return _page != null;
            _dll = (byte*)GetModuleHandleW("CrusaderDE.dll");
            if (_dll == null) { SpeedPart.Log.LogWarning("Native: CrusaderDE.dll not found - native parts off."); return false; }
            _page = AllocNear(_dll);
            if (_page == null) { SpeedPart.Log.LogWarning("Native: no memory near the DLL - native parts off."); return false; }
            return true;
        }

        /// <summary>One flag byte in the stub page (0 = original behaviour).</summary>
        internal static byte* NewFlag() { byte* f = _page + 0xF00 + (_flags++); *f = 0; return f; }

        internal static bool Matches(int callRva, int targetRva)
        {
            byte* call = _dll + callRva;
            return call[0] == 0xE8 && *(int*)(call + 1) == targetRva - (callRva + 5);
        }

        /// <summary>Redirects the call at callRva (must currently call targetRva). alt == null: plain "ret" when the flag is set.</summary>
        internal static bool Redirect(int callRva, int targetRva, byte* flag, void* alt)
        {
            if (!Matches(callRva, targetRva) || _stubs >= 8) return false;
            byte* call = _dll + callRva;
            byte* stub = _page + 0x40 * _stubs++;
            byte* origPtr = stub + 0x20, altPtr = stub + 0x28;
            int i = 0;
            stub[i++] = 0x80; stub[i++] = 0x3D; *(int*)(stub + i) = (int)(flag - (stub + i + 5)); i += 4; stub[i++] = 0x00;   // cmp byte ptr [rip+d32], 0
            stub[i++] = 0x75; stub[i++] = 0x06;                                                                              // jne alt
            stub[i++] = 0xFF; stub[i++] = 0x25; *(int*)(stub + i) = (int)(origPtr - (stub + i + 4)); i += 4;                 // jmp [orig]
            if (alt == null) stub[i++] = 0xC3;                                                                               // alt: ret
            else { stub[i++] = 0xFF; stub[i++] = 0x25; *(int*)(stub + i) = (int)(altPtr - (stub + i + 4)); i += 4; }         // alt: jmp [altptr]
            *(ulong*)origPtr = (ulong)(_dll + targetRva);
            *(ulong*)altPtr = (ulong)alt;
            FlushInstructionCache(GetCurrentProcess(), (IntPtr)stub, (IntPtr)0x40);
            if (!VirtualProtect((IntPtr)call, (IntPtr)5, 0x40, out uint old)) return false;
            *(int*)(call + 1) = (int)(stub - (call + 5));
            VirtualProtect((IntPtr)call, (IntPtr)5, old, out _);
            FlushInstructionCache(GetCurrentProcess(), (IntPtr)call, (IntPtr)5);
            return true;
        }

        /// <summary>
        /// Machine code for a hidden step in place of the frame start 0x1a3ee0 (rcx = display writer object): everything the original
        /// does except the frame counter and the swap of the "previous/current" object lists - the two per-step resets, the
        /// "in step" mark and the hand-over of records queued between steps (tail call to the DLL's memcpy at memcpyRva).
        /// </summary>
        internal static void* FrameStartLite(int memcpyRva)
        {
            byte* s = _page + 0x400; int i = 0;
            s[i++] = 0x48; s[i++] = 0xC7; s[i++] = 0x81; *(int*)(s + i) = 0x102DA78; i += 4; *(int*)(s + i) = -1; i += 4;   // mov qword [rcx+0x102DA78], -1
            s[i++] = 0x48; s[i++] = 0xC7; s[i++] = 0x81; *(int*)(s + i) = 0x102DA80; i += 4; *(int*)(s + i) = -1; i += 4;   // mov qword [rcx+0x102DA80], -1
            s[i++] = 0xC6; s[i++] = 0x81; *(int*)(s + i) = 0x102DA74; i += 4; s[i++] = 0x01;                                // mov byte [rcx+0x102DA74], 1
            s[i++] = 0x4C; s[i++] = 0x63; s[i++] = 0x41; s[i++] = 0x08;                                                     // movsxd r8, dword [rcx+8]
            s[i++] = 0x45; s[i++] = 0x85; s[i++] = 0xC0;                                                                    // test r8d, r8d
            s[i++] = 0x7E; s[i++] = 0x1C;                                                                                   // jle done
            s[i++] = 0x4D; s[i++] = 0x6B; s[i++] = 0xC0; s[i++] = 0x2A;                                                     // imul r8, r8, 42
            s[i++] = 0x48; s[i++] = 0x8D; s[i++] = 0x91; *(int*)(s + i) = 0x10C9E8C; i += 4;                                // lea rdx, [rcx+0x10C9E8C]
            s[i++] = 0x48; s[i++] = 0x8B; s[i++] = 0x09;                                                                    // mov rcx, [rcx]
            s[i++] = 0xFF; s[i++] = 0x25; *(int*)(s + i) = 0; i += 4; *(ulong*)(s + i) = (ulong)(_dll + memcpyRva); i += 8;   // jmp memcpy(dst, src, len)
            s[i++] = 0xC3;                                                                                                  // done: ret
            FlushInstructionCache(GetCurrentProcess(), (IntPtr)s, (IntPtr)i);
            return s;
        }

        private static byte* AllocNear(byte* b)
        {
            ulong start = (ulong)b & ~0xFFFFUL;
            for (ulong off = 0x10000; off < 0x7FF00000UL; off += 0x10000)
            {
                foreach (ulong a in new[] { start - off, start + 0x9000000UL + off })
                {
                    IntPtr p = VirtualAlloc((IntPtr)a, (IntPtr)0x1000, 0x3000, 0x40);
                    if (p == IntPtr.Zero) continue;
                    long dist = (long)p - (long)b;
                    if (dist > -0x7F000000L && dist < 0x7F000000L) return (byte*)p;
                    VirtualFree(p, IntPtr.Zero, 0x8000);
                }
            }
            return null;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string n);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr a, IntPtr size, uint type, uint prot);
        [DllImport("kernel32")] private static extern bool VirtualFree(IntPtr a, IntPtr size, uint type);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr a, IntPtr size, uint prot, out uint old);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr p, IntPtr a, IntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
    }
}
