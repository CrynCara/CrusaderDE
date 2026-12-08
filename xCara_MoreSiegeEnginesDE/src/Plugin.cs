// More Siege Engines (xCara) – AI lords bring more siege engines to their attacks.
// SHC DE 2.8.0.2 (build 24816905, CrusaderDE.dll SHA-256 FBCB9319…2831E2).
//
// Part 1 – engineer ramp (code cave at 0x2CE73 inside the recruiting check 0x2CE40):
//   The game recruits at most min(siege_eng_amount, 4 · previous attacks) engineers for an attack (shl edx,2 at 0x2CE7F).
//   With "no ramp" only siege_eng_amount applies.
// Part 2 – several passes (code cave instead of call 0x2B080 at 0x3C509, attack state 2 → 3):
//   0x2B080 builds the siege_machines list (8 slots) once per attack, as long as the engineer group can crew the engines
//   (tables 0x2C80B0 type / 0x2C80C8 engineers / 0x2C8098 tent). The cave calls it up to "passes" times; every pass uses
//   the engineers that are left.
// The idea of repeating the game's own build step is also found in "LargerSiegeForces" of the UCP3 extension
// AIC Tactics (SHC 1.41); this is an independent implementation for the Definitive Edition.
// Per AI lord in the .lordjson next to "lord":   "siege_engines": { "no_ramp": 1, "passes": 3 }
// Without that block the values from xcara.belagerungde.cfg apply.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace xCara.MoreSiegeEnginesDE
{
    [BepInPlugin(Guid, "More Siege Engines", Version)]
    [BepInDependency("APIShared_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "xcara.belagerungde";
        public const string Version = "0.1.0";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> NoRamp, LogDetails;
        internal static ConfigEntry<int> Passes;

        internal static IntPtr TableRamp, TablePasses;   // 9 dwords each (players 0..8): 0 = unchanged game
        internal static IntPtr Calls;                    // counter: calls of cave 2 (attack starts with engine building)
        private bool _done;

        private void Awake()
        {
            Log = Logger;
            var c = Config;
            NoRamp = c.Bind("Siege", "NoEngineerRamp", true, "Recruit attack engineers up to siege_eng_amount right away instead of 4 per previous attack (lordjson: siege_engines.no_ramp 0/1).");
            Passes = c.Bind("Siege", "Passes", 3, "How often the siege_machines list is built per attack, as long as there are engineers (1 = unchanged game, at most 8; lordjson: siege_engines.passes).");
            LogDetails = c.Bind("General", "Log", true, "Write the values per AI lord and the number of engines per attack to the log.");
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

        private const long RVA_RAMP = 0x2CE73, RVA_RAMP_NEXT = 0x2CE82, RVA_CALL = 0x3C509, F_ENGINES = 0x2B080;

        private static void Apply(long b)
        {
            byte[] rampOriginal = Native.Hex("41 8B 94 32 F4 E6 79 03 33 FF FF C8 C1 E2 02");
            byte[] callOriginal = Native.Hex("E8 72 EB FE FF");
            bool rampOk = Native.Same(Native.Read(b + RVA_RAMP, 15), rampOriginal);
            bool callOk = Native.Same(Native.Read(b + RVA_CALL, 5), callOriginal)
                && Native.Same(Native.Read(b + 0x3C4FD, 12), Native.Hex("8B D3 41 C7 06 03 00 00 00 48 8B CF"))   // mov edx,ebx; mov [r14],3; mov rcx,rdi
                && Native.Same(Native.Read(b + F_ENGINES, 8), Native.Hex("89 54 24 10 41 54 41 55"));
            if (!rampOk) Log.LogWarning($"[ramp] original bytes at 0x2CE73 do not match ({Native.Text(Native.Read(b + RVA_RAMP, 15))}) – the ramp stays unchanged.");
            if (!callOk) Log.LogWarning("[passes] original bytes at 0x3C4FD/0x2B080 do not match – one pass (unchanged game).");

            IntPtr cave = Native.AllocCave(b);
            if (cave == IntPtr.Zero) { Log.LogError("No memory for the code cave near CrusaderDE.dll – nothing patched."); }
            else
            {
                long h = cave.ToInt64();
                TableRamp = new IntPtr(h + 0x400); TablePasses = new IntPtr(h + 0x440); Calls = new IntPtr(h + 0x480);
                Marshal.Copy(new byte[0x80], 0, TableRamp, 0x80);
                if (rampOk && Registry.Register("ramp", new List<(long, int, int)> { (RVA_RAMP, 15, Registry.Exclusive) }))
                    PatchRamp(b, h);
                if (callOk && Registry.Register("passes", new List<(long, int, int)> {
                        (RVA_CALL, 5, Registry.Exclusive), (0x3C4FD, 12, Registry.Observe), (F_ENGINES, 1, Registry.CallOnly) }))
                    PatchPasses(b, h + 0x100);
            }
            SimTick.Register("siege", Control.Tick, b);
        }

        // Cave 1: player p = r10 / 0x583C; table[p] != 0 → limit = table[p] (0x7FFF: only siege_eng_amount), else 4 · attacks.
        private static void PatchRamp(long b, long h)
        {
            var a = new Asm(h)
                .B("41 8B 94 32 F4 E6 79 03")      // mov edx,[r10+rsi+379E6F4h]  (previous attacks)
                .B("33 FF").B("FF C8")              // xor edi,edi ; dec eax
                .B("31 C9").B("45 89 D0")           // xor ecx,ecx ; mov r8d,r10d
                .Label("divide")
                .B("45 85 C0").J8("74", "found")    // test r8d,r8d ; jz found
                .B("83 F9 08").J8("73", "vanilla")  // cmp ecx,8 ; jae vanilla
                .B("41 81 E8 3C 58 00 00")          // sub r8d,583Ch
                .B("FF C1").J8("EB", "divide")      // inc ecx ; jmp divide
                .Label("found")
                .B("4C 8D 05").Rel32(TableRamp.ToInt64())  // lea r8,[table]
                .B("45 8B 04 88")                   // mov r8d,[r8+rcx*4]
                .B("45 85 C0").J8("74", "vanilla")  // test r8d,r8d ; jz vanilla
                .B("44 89 C2")                      // mov edx,r8d
                .Jmp(b + RVA_RAMP_NEXT)             // continue at cdqe
                .Label("vanilla")
                .B("C1 E2 02")                      // shl edx,2
                .Jmp(b + RVA_RAMP_NEXT);
            byte[] code = a.Done();
            if (code.Length > 0x100) throw new InvalidOperationException("cave 1 too large");
            Marshal.Copy(code, 0, new IntPtr(h), code.Length);
            Native.Write(b + RVA_RAMP, Native.Jump(b + RVA_RAMP, h, 15));
            Log.LogInfo($"[ramp] applied: engineer limit selectable per AI (cave 0x{h:X}).");
        }

        // Cave 2 (instead of call 0x2B080, rdi = AI object, ebx = player): first call as in the game, then table[p] − 1 more.
        private static void PatchPasses(long b, long h)
        {
            var a = new Asm(h)
                .B("48 83 EC 28")                   // sub rsp,28h
                .B("48 8D 05").Rel32(Calls.ToInt64()).B("FF 00")     // lea rax,[counter] ; inc dword [rax] (diagnostics)
                .B("48 89 F9").B("89 DA").Call(b + F_ENGINES)        // mov rcx,rdi ; mov edx,ebx ; call 0x2B080
                .B("89 D9").B("83 F9 09").J8("73", "end")            // mov ecx,ebx ; cmp ecx,9 ; jae end
                .B("48 8D 05").Rel32(TablePasses.ToInt64())          // lea rax,[table]
                .B("8B 04 88").B("FF C8")           // mov eax,[rax+rcx*4] ; dec eax
                .B("83 F8 07").J8("7E", "ok").B("B8 07 00 00 00")    // at most 7 more
                .Label("ok").B("89 44 24 20")       // mov [rsp+20h],eax
                .Label("loop")
                .B("83 7C 24 20 00").J8("7E", "end")                 // cmp dword [rsp+20h],0 ; jle end
                .B("FF 4C 24 20")                   // dec dword [rsp+20h]
                .B("48 89 F9").B("89 DA").Call(b + F_ENGINES)
                .J8("EB", "loop")
                .Label("end").B("48 83 C4 28").B("C3");
            byte[] code = a.Done();
            Marshal.Copy(code, 0, new IntPtr(h), code.Length);
            Native.Write(b + RVA_CALL, Native.Jump(b + RVA_CALL, h, 5, 0xE8));
            Log.LogInfo($"[passes] applied: siege engine list built several times per attack (cave 0x{h:X}).");
        }
    }
}
