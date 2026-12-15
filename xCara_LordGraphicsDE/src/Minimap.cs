// The minimap shows the land of European lords in the colours of the Stronghold ground.
//
// The DLL paints the minimap tile by tile from fixed colour lists (function at RVA 0xf5a40); it knows no graphics. At two places (normal
// view and friend/foe view) the ground colour is final in ebx; trees, walls, moats and the height shading follow. A short piece of
// machine code there looks into a table: one byte per tile (0 = the game's colour, else the number of a row of 8 shades).
// The table is filled only when Ground.cs rebuilds the land. Drawing computes nothing and no picture is processed afterwards.
// Display only, no game state. If the bytes do not match (another build of the DLL), nothing is changed.
using System;
using System.IO;
using System.Runtime.InteropServices;
using SHCDESE.API;

namespace xCara.LordGraphicsDE
{
    internal static unsafe class Minimap
    {
        private const int Tiles = 0x50000, CodeBytes = 0x1000;
        // no ground colour: sea, map edge, rock, stone, iron, river, ford, swamp, pitch
        private const uint NoGround = 0xA03E00B1u;
        private const byte Beach = 0x20;
        private static readonly int[] Sites = { 0xf61b4, 0xf67cc };
        // bt r8d,1Eh ; jae +0Ch ; and edx,3
        private static readonly byte[] Expected = { 0x41, 0x0F, 0xBA, 0xE0, 0x1E, 0x73, 0x0C, 0x83, 0xE2, 0x03 };

        // Mean colours of the ground atlases (desert / full step of grassland, edge, fertile); the minimap is brighter than the ground itself.
        private static readonly float[] Desert = { 196, 160, 113 };
        private static readonly float[][] Target = { new float[] { 106, 94, 49 }, new float[] { 96, 92, 41 }, new float[] { 86, 90, 32 } };
        private const float Brighter = 1.2f;
        private static readonly float[] Shade = { 1f, .9f, 1.06f, 1.13f, 1.06f, 1f, .94f, 1.08f };

        private static byte* _dll, _page, _table;
        private static readonly byte*[] _jump = new byte*[2];

        internal static void Register()
        {
            try
            {
                _dll = (byte*)GetModuleHandleW("CrusaderDE.dll");
                // As early as possible: while no simulation step runs, nothing executes these places.
                if (_dll == null) _dll = (byte*)LoadLibraryW(Path.Combine(UnityEngine.Application.dataPath, "Plugins", "x86_64", "CrusaderDE.dll"));
                if (_dll == null) { Plugin.Log.LogWarning("Minimap: CrusaderDE.dll not found, stays as in the game."); return; }
                foreach (int rva in Sites)
                    for (int i = 0; i < Expected.Length; i++)
                        if (_dll[rva + i] != Expected[i]) { Plugin.Log.LogWarning("Minimap: the game code does not match (0x" + rva.ToString("x") + "), stays as in the game."); return; }
                _page = AllocNear(_dll, CodeBytes + Tiles);
                if (_page == null) { Plugin.Log.LogWarning("Minimap: no memory near the DLL, stays as in the game."); return; }
                _table = _page + CodeBytes;
                BuildColours((uint*)(_page + 0x200));
                for (int i = 0; i < Sites.Length; i++) _jump[i] = BuildCode(_page + 0x80 * i, Sites[i]);
                FlushInstructionCache(GetCurrentProcess(), (IntPtr)_page, (IntPtr)CodeBytes);
                if (Hook(true)) Plugin.Log.LogInfo("Minimap: ground colours of the territories registered.");
                else { Hook(false); _table = null; Plugin.Log.LogWarning("Minimap: the game code cannot be changed, stays as in the game."); }
            }
            catch (Exception e) { _table = null; Plugin.Log.LogWarning("Minimap: " + e.Message); }
        }

        /// <summary>Takes over the land just computed: step per tile (map) and ground class (0 grassland, 1 edge, 2 fertile).</summary>
        internal static void Apply(byte[] map, byte[] kind, int width)
        {
            if (_table == null) return;
            var tm = GameTileManagerAPI.Instance;
            int n = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // Walk the tiles, not x/y: outside the map diamond GetTileId points to tiles of other rows.
            for (int id = 0; id < Tiles && tm.IsValidTileId(id); id++)
            {
                var pos = tm.GetTileVectorFromId(id);
                int k = pos.Y * width + pos.X;
                if (pos.X >= width || k >= map.Length) { _table[id] = 0; continue; }
                int step = map[k] >> 4;
                byte row = step == 0 || ((byte)tm.GetTileType(id) & Beach) != 0 ? (byte)0 : (byte)(kind[k] * 7 + step);
                _table[id] = row;
                if (row != 0) n++;
            }
            Plugin.Log.LogInfo($"Minimap: {n} tiles in Stronghold colours ({clock.Elapsed.TotalMilliseconds:F1} ms).");
        }

        internal static void Clear()
        {
            if (_table == null) return;
            for (int i = 0; i < Tiles; i++) _table[i] = 0;
        }

        // Row 1..21 = class * 7 + step, 8 shades each (the game picks a fixed shade per tile); ARGB
        private static void BuildColours(uint* target)
        {
            for (int kl = 0; kl < 3; kl++)
                for (int s = 1; s <= 7; s++)
                    for (int t = 0; t < 8; t++)
                    {
                        uint colour = 0xFF;
                        for (int c = 0; c < 3; c++)
                        {
                            float w = (Desert[c] + (Target[kl][c] * Brighter - Desert[c]) * s / 7f) * Shade[t];
                            colour = colour << 8 | (uint)Math.Max(0, Math.Min(255, (int)(w + .5f)));
                        }
                        target[(kl * 7 + s) * 8 + t] = colour;
                    }
        }

        // On entry: ebx = ground colour, r8d = tile flags, r11 = tile * 2, rdx = random number of the tile; rax is free.
        private static byte* BuildCode(byte* s, int rva)
        {
            byte* p = s;
            void B(params byte[] b) { foreach (byte x in b) *p++ = x; }
            void Rel(byte* to) { *(int*)p = (int)(to - (p + 4)); p += 4; }
            B(0x41, 0xF7, 0xC0); *(uint*)p = NoGround; p += 4;     // test r8d, NoGround
            B(0x75, 0x00); byte* j1 = p;                            // jne original
            B(0x49, 0x8B, 0xC3, 0x48, 0xD1, 0xE8);                  // mov rax, r11 ; shr rax, 1
            B(0x52);                                                // push rdx
            B(0x48, 0x8D, 0x15); Rel(_table);                     // lea rdx, [table]
            B(0x0F, 0xB6, 0x04, 0x02, 0x85, 0xC0);                  // movzx eax, byte [rdx+rax] ; test eax, eax
            B(0x74, 0x00); byte* j2 = p;                            // je back
            B(0x8B, 0x1C, 0x24, 0x83, 0xE3, 0x07);                  // mov ebx, [rsp] ; and ebx, 7
            B(0x8D, 0x04, 0xC3);                                    // lea eax, [rbx+rax*8]
            B(0x48, 0x8D, 0x15); Rel(_page + 0x200);               // lea rdx, [colours]
            B(0x8B, 0x1C, 0x82);                                    // mov ebx, [rdx+rax*4]
            j2[-1] = (byte)(p - j2);
            B(0x5A);                                                // back: pop rdx
            j1[-1] = (byte)(p - j1);
            B(0x41, 0x0F, 0xBA, 0xE0, 0x1E);                        // original: bt r8d, 1Eh
            B(0x0F, 0x83); Rel(_dll + rva + 19);                    // jae
            B(0xE9); Rel(_dll + rva + 7);                           // jmp
            return s;
        }

        /// <summary>Writes the jump or puts the original bytes back.</summary>
        internal static bool Hook(bool on)
        {
            for (int i = 0; i < Sites.Length; i++)
            {
                byte* z = _dll + Sites[i];
                if (!VirtualProtect((IntPtr)z, (IntPtr)7, 0x40, out uint old)) return false;
                if (on) { z[0] = 0xE9; *(int*)(z + 1) = (int)(_jump[i] - (z + 5)); z[5] = z[6] = 0x90; }
                else for (int b = 0; b < 7; b++) z[b] = Expected[b];
                VirtualProtect((IntPtr)z, (IntPtr)7, old, out _);
                FlushInstructionCache(GetCurrentProcess(), (IntPtr)z, (IntPtr)7);
            }
            return true;
        }

        private static byte* AllocNear(byte* b, int size)
        {
            ulong start = (ulong)b & ~0xFFFFUL;
            for (ulong off = 0x100000; off < 0x70000000UL; off += 0x10000)
                foreach (ulong a in new[] { start - off, start + 0x9000000UL + off })
                {
                    IntPtr p = VirtualAlloc((IntPtr)a, (IntPtr)size, 0x3000, 0x40);
                    if (p == IntPtr.Zero) continue;
                    long distance = (long)p - (long)b;
                    if (distance > -0x7F000000L && distance < 0x7F000000L) return (byte*)p;
                    VirtualFree(p, IntPtr.Zero, 0x8000);
                }
            return null;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string n);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr LoadLibraryW(string n);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr a, IntPtr size, uint type, uint protection);
        [DllImport("kernel32")] private static extern bool VirtualFree(IntPtr a, IntPtr size, uint type);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr a, IntPtr size, uint protection, out uint old);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr p, IntPtr a, IntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
    }
}
