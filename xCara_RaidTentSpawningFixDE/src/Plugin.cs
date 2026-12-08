// Raid Tent Spawning Fix (xCara) – AI lords place their raid siege engines (harrasment_machines) again.
// SHC DE 2.8.0.2 (build 24816905, CrusaderDE.dll SHA-256 FBCB9319…2831E2).
//
// The bug: the raid routine 0x2ECD0 looks for a free 5×5 cell for the tent via 0x54CC0 → 0x58BE0. Its reference is the region
// of tile (keep/5·5). If that tile lies on a building (region 0), no cell counts as connected and the AI never places a raid
// tent. Otherwise the search only accepts completely empty cells and, around a developed castle, runs far out – often to an
// enemy castle, where the tent then fails.
//
// The fix:
//   Cave A instead of `call 0x54CC0` at 0x2EF28: if the spot search (C#, SpotSearch.cs) has a cell for the player (ebp),
//     it is written to 0x36637AC/0x36637B0 and 1 is returned; otherwise the original search runs.
//   Cave B instead of `call 0x6D580` at 0x2EF8A: calls the placement and records per player the error flag (0x60AD4AC),
//     the cell used and the attempt count; the cell is then released and C# looks for the next one.
//   Rams leave a raid tent with role 0 (catapults and fire ballistas with raid role 21). Rams appearing at one of our tents get
//     role 21 and the raid target (+0xA8A), so a controller such as Raid Siege Rams can pick them up.
// Per AI lord in the .lordjson next to "lord":   "raid_tents": { "enabled": 1, "radius": 12, "enemy_distance": 8 }
// Without the block the values from xcara.raidtentspawningfixde.cfg apply.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace xCara.RaidTentSpawningFixDE
{
    [BepInPlugin(Guid, "Raid Tent Spawning Fix", Version)]
    [BepInDependency("APIShared_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.raidtentspawningfixde";
        public const string Version = "1.0.0";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled, MarkRams, LogDetails;
        internal static ConfigEntry<int> Radius, EnemyDistance, BlockTicks;

        // tables per player 0..8 (dword) in the cave page
        internal static IntPtr TabCell, TabHandedOut, TabFlag, TabAttempts, TabUsed;
        private bool _done;

        private void Awake()
        {
            Log = Logger;
            var c = Config;
            Enabled = c.Bind("RaidTents", "Enabled", true, "Place raid tents (harrasment_machines) on a spot found near the AI's own castle (lordjson: enabled 0/1).");
            Radius = c.Bind("RaidTents", "Radius", 12, new ConfigDescription("Largest distance of the tent spot from the keep, in 5×5 cells (12 = 60 tiles; lordjson: radius).", new AcceptableValueRange<int>(2, 40)));
            EnemyDistance = c.Bind("RaidTents", "EnemyDistance", 8, new ConfigDescription("Minimum distance of the tent spot to foreign units, in tiles (lordjson: enemy_distance).", new AcceptableValueRange<int>(0, 40)));
            BlockTicks = c.Bind("RaidTents", "BlockTicks", 3000, new ConfigDescription("Game ticks a used or rejected spot stays blocked.", new AcceptableValueRange<int>(100, 100000)));
            MarkRams = c.Bind("RaidTents", "MarkRams", true, "Rams leaving a raid tent get raid role 21 and the raid target (the game leaves them standing with role 0). Raid Siege Rams then drives them to the enemy.");
            LogDetails = c.Bind("General", "Log", true, "Write spots and results to the log.");
            try { Lords.DataPath = UnityEngine.Application.persistentDataPath; } catch (Exception e) { Logger.LogWarning("persistentDataPath: " + e.Message); }

            new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 1200 && !_done; i++)
                {
                    IntPtr b = Native.FindModule();
                    if (b != IntPtr.Zero)
                    {
                        _done = true;
                        Log.LogInfo($"CrusaderDE.dll found at 0x{b.ToInt64():X}");
                        try { Apply(b.ToInt64()); } catch (Exception e) { Log.LogError(e.ToString()); }
                        return;
                    }
                    System.Threading.Thread.Sleep(500);
                }
                if (!_done) Log.LogError("CrusaderDE.dll not found after 10 minutes – nothing applied.");
            }) { IsBackground = true, Name = Guid }.Start();
        }

        internal const long RVA_SEARCH = 0x2EF28, RVA_SEARCH_NEXT = 0x2EF2D, RVA_PLACE = 0x2EF8A, RVA_PLACE_NEXT = 0x2EF8F;
        internal const long F_SEARCH = 0x54CC0, F_PLACE = 0x6D580, GRID = 0x34A9F70, CELL_X = 0x36637AC, CELL_Y = 0x36637B0, FLAG = 0x60AD4AC;

        private static void Apply(long b)
        {
            if (!Enabled.Value) { Log.LogInfo("Disabled (RaidTents.Enabled = false)."); return; }
            // check context: lea rcx,[grid]; mov [..+3914h],eax; call 0x54CC0 – and mov eax,[cellX]; lea r8d,[rax+rax*4]; call 0x6D580
            bool ok = Native.Same(Native.Read(b + 0x2EF19, 20), Native.Hex("48 8D 0D 50 B0 47 03 42 89 84 2B E4 E6 79 03 E8 93 5D 02 00"))
                   && Native.Same(Native.Read(b + 0x2EF80, 15), Native.Hex("8B 05 26 48 63 03 44 8D 04 80 E8 F1 E5 03 00"))
                   && Native.Same(Native.Read(b + 0x2EF0C, 2), Native.Hex("8B D5"))     // mov edx,ebp (ebp = player)
                   && Native.Same(Native.Read(b + 0x2EF54, 2), Native.Hex("8B D5"));
            if (!ok)
            {
                Log.LogError($"Original bytes in the raid routine do not match (0x2EF19: {Native.Text(Native.Read(b + 0x2EF19, 20))}) – nothing applied.");
                return;
            }
            IntPtr cave = Native.AllocCave(b);
            if (cave == IntPtr.Zero) { Log.LogError("No memory for the code cave near CrusaderDE.dll – nothing applied."); return; }
            long h = cave.ToInt64();
            TabCell = new IntPtr(h + 0x400); TabHandedOut = new IntPtr(h + 0x440); TabFlag = new IntPtr(h + 0x480);
            TabAttempts = new IntPtr(h + 0x4C0); TabUsed = new IntPtr(h + 0x500);
            Marshal.Copy(new byte[0x140], 0, TabCell, 0x140);

            if (!Registry.Register("raidtents", new List<(long, int, int)> {
                    (RVA_SEARCH, 5, Registry.Exclusive), (RVA_PLACE, 5, Registry.Exclusive),
                    (F_SEARCH, 1, Registry.CallOnly), (F_PLACE, 1, Registry.CallOnly) }))
                return;

            // Cave A (instead of call 0x54CC0; rcx = grid, edx = ebp = player)
            var a = new Asm(h)
                .B("89 E9")                                   // mov ecx,ebp
                .B("83 F9 08").J8("77", "orig")               // cmp ecx,8 ; ja orig
                .B("48 8D 05").Rel32(TabCell.ToInt64())       // lea rax,[cell]
                .B("8B 04 88")                                // mov eax,[rax+rcx*4]
                .B("85 C0").J8("74", "orig")                  // test eax,eax ; jz orig
                .B("48 8D 15").Rel32(TabHandedOut.ToInt64())  // lea rdx,[handed out]
                .B("FF 04 8A")                                // inc dword [rdx+rcx*4]
                .B("89 C2").B("81 E2 FF FF 00 00")            // mov edx,eax ; and edx,0FFFFh
                .B("89 15").Rel32(b + CELL_X)                 // mov [cellX],edx
                .B("C1 E8 10")                                // shr eax,16
                .B("89 05").Rel32(b + CELL_Y)                 // mov [cellY],eax
                .B("B8 01 00 00 00")                          // mov eax,1
                .Jmp(b + RVA_SEARCH_NEXT)
                .Label("orig")
                .B("48 8D 0D").Rel32(b + GRID)                // lea rcx,[grid]
                .B("89 EA")                                   // mov edx,ebp
                .Call(b + F_SEARCH)
                .Jmp(b + RVA_SEARCH_NEXT);
            byte[] codeA = a.Done();

            // Cave B (instead of call 0x6D580; arguments are in place, rsp unchanged because entered by jmp)
            long hb = h + 0x100;
            var bb = new Asm(hb)
                .Call(b + F_PLACE)
                .B("89 E9")                                   // mov ecx,ebp
                .B("83 F9 08").J8("77", "end")                // cmp ecx,8 ; ja end
                .B("8B 15").Rel32(b + FLAG)                   // mov edx,[flag]
                .B("48 8D 05").Rel32(TabFlag.ToInt64())       // lea rax,[tabFlag]
                .B("89 14 88")                                // mov [rax+rcx*4],edx
                .B("48 8D 05").Rel32(TabCell.ToInt64())       // lea rax,[cell]
                .B("8B 14 88")                                // mov edx,[rax+rcx*4]
                .B("C7 04 88 00 00 00 00")                    // mov dword [rax+rcx*4],0   (cell used up)
                .B("48 8D 05").Rel32(TabUsed.ToInt64())       // lea rax,[used]
                .B("89 14 88")                                // mov [rax+rcx*4],edx
                .B("48 8D 05").Rel32(TabAttempts.ToInt64())   // lea rax,[attempts]
                .B("FF 04 88")                                // inc dword [rax+rcx*4]
                .Label("end")
                .Jmp(b + RVA_PLACE_NEXT);
            byte[] codeB = bb.Done();
            if (codeA.Length > 0x100 || codeB.Length > 0x100) throw new InvalidOperationException("cave too large");
            Marshal.Copy(codeA, 0, new IntPtr(h), codeA.Length);
            Marshal.Copy(codeB, 0, new IntPtr(hb), codeB.Length);
            Native.Write(b + RVA_PLACE, Native.Jump(b + RVA_PLACE, hb, 5));
            Native.Write(b + RVA_SEARCH, Native.Jump(b + RVA_SEARCH, h, 5));
            Log.LogInfo($"[raidtents] applied: raid tent spot from own search (caves 0x{h:X} / 0x{hb:X}).");
            SimTick.Register("raidtents", SpotSearch.Tick, b);
        }
    }
}
