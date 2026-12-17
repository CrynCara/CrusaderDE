// Display export on demand. Radar refresh is coordinated by APIShared.
//
// DLL_RunTick (CrusaderDE.dll RVA 0x86680, build 24816905) does display-only work in every step:
//   0x8688a  call 0x1a3ee0  frame start: frame counter +1, swap the "previous/current" object lists, hand over queued records
//   0x86a68  call 0x41d60   walk the visible map section; write add/update records (hash per object), stamp what was seen
//   0x86ab2  call 0x19d430  delete records for every object of the previous list that was not stamped in this frame
//   0x86b9b  call 0xf5a40   draw the whole minimap (800x800 ARGB)
// The list writers are only reached from 0x41d60 (all callers in the DLL were checked). So the first three form one closed
// unit: if ALL THREE are left out for a step, the display lists stay at the last exported step and the next exported step produces
// correct updates and deletes against it. Leaving out only 0x41d60 is wrong: the list swap and the delete pass
// then see an empty "current" list and delete every visible object, which the next export has to create again.
// Records the simulation itself writes (sounds, texts, scenario list, achievements) do not go through these calls.
//
// A step is "shown" (full export) once per Unity frame, at the latest after MaxHiddenMs, and always while paused or when the rate is
// not active. APIShared owns the entire radar path.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    internal static unsafe class Export
    {
        private const int FrameStartCall = 0x8688a, FrameStartFn = 0x1a3ee0, MemcpyFn = 0x1a8ee0;
        private const int ViewCall = 0x86a68, ViewFn = 0x41d60;
        private const int DiffCall = 0x86ab2, DiffFn = 0x19d430;
        internal static bool OnlySpectator;
        internal static int MaxHiddenMs;
        internal static volatile bool Force = true;
        internal static bool StepShown = true;
        private static volatile int frame;
        private static int shownFrame = -1;
        private static byte* skip;
        private static long lastShown;
        private static volatile bool ready;

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.getFreeBuffer)),
                postfix: new HarmonyMethod(typeof(Export), nameof(FreePostfix)) { priority = Priority.Last });
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.resetBuffers)),
                postfix: new HarmonyMethod(typeof(Export), nameof(Reset)));
            UnityEngine.Application.onBeforeRender += () => frame++;
        }

        private static void Reset()
        {
            State.Reset();
            Force = true;
            StepShown = true;
            if (ready) *skip = 0;
        }

        // Only the writer selects the export path. A skipped step never suppresses radar.
        private static void FreePostfix(bool writing, MemoryBuffers.MemBuffer __result)
        {
            StepShown = true;
            if (!ready) return;
            *skip = 0;
            if (!writing || __result == null) return;
            var director = Director.instance;
            long now = Stopwatch.GetTimestamp();
            int current = frame;
            StepShown = !SpeedPart.ActiveRate(director) || Force || director.Paused ||
                (OnlySpectator && !Spectator()) || current != shownFrame ||
                (now - lastShown) * 1000 >= (long)MaxHiddenMs * Stopwatch.Frequency;
            *skip = StepShown ? (byte)0 : (byte)1;
            if (StepShown) { lastShown = now; shownFrame = current; Force = false; }
        }

        private static bool Spectator()
        {
            var gs = GameData.Instance?.lastGameState;
            return gs != null && gs.spectatorMode != 0;
        }

        // Diagnosis (main thread): units the display holds (GameMap.chimps) against the units in the DLL's current display list.
        // "display_only" staying above 0 would be ghost figures, "dll_only" staying above 0 lost figures; short differences
        // are buffers still waiting. Exact when called a moment after the speed went back to <= 90 (every step exported).
        private static AccessTools.FieldRef<GameMap, Dictionary<int, Chimp>> _chimps;
        private static readonly HashSet<int> NativeIds = new HashSet<int>();
        private static object _engineLock;
        internal static string Consistency()
        {
            try
            {
                if (Native.Dll == null || GameMap.instance == null) return "-";
                if (_chimps == null) _chimps = AccessTools.FieldRefAccess<GameMap, Dictionary<int, Chimp>>("chimps");
                // Read the DLL list between two steps (engine lock), otherwise a step in progress shows a half-filled list.
                if (_engineLock == null) _engineLock = AccessTools.Field(typeof(EngineInterface), "threadLock")?.GetValue(null);
                bool got = false;
                try
                {
                    if (_engineLock != null) { System.Threading.Monitor.TryEnter(_engineLock, 200, ref got); if (!got) return "locked"; }
                    byte* w = Native.Dll + 0xA98820;
                    short* list = *(short**)(w + 0xA3166 * 8);
                    int* cnt = *(int**)(w + 0xA3168 * 8);
                    if (list == null || cnt == null) return "-";
                    int n = *cnt; if (n < 0 || n > 5000) return "n=" + n;
                    NativeIds.Clear();
                    for (int i = 0; i < n; i++) NativeIds.Add(list[i]);
                }
                finally { if (got) System.Threading.Monitor.Exit(_engineLock); }
                var d = _chimps(GameMap.instance);
                int onlyDisplay = 0, both = 0;
                foreach (var k in d.Keys) { if (NativeIds.Contains(k)) both++; else onlyDisplay++; }
                return d.Count + "/" + NativeIds.Count + " display_only=" + onlyDisplay + " dll_only=" + (NativeIds.Count - both);
            }
            catch (Exception e) { return e.GetType().Name; }
        }

        internal static void Start()
        {
            try
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var file = System.IO.File.OpenRead(System.IO.Path.Combine(UnityEngine.Application.dataPath, "Plugins", "x86_64", "CrusaderDE.dll")))
                    if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2")
                        throw new InvalidOperationException("Unsupported native build.");
                if (!Native.Init()) return;
                if (!Native.Matches(FrameStartCall, FrameStartFn) || !Native.Matches(ViewCall, ViewFn) || !Native.Matches(DiffCall, DiffFn))
                    throw new InvalidOperationException("Export call sites changed or already patched.");
                skip = Native.NewFlag();
                if (!Native.Redirect(FrameStartCall, FrameStartFn, skip, Native.FrameStartLite(MemcpyFn)) ||
                    !Native.Redirect(ViewCall, ViewFn, skip, null) || !Native.Redirect(DiffCall, DiffFn, skip, null))
                    throw new InvalidOperationException("Export redirection failed. Keeping full exports.");
                ready = true;
            }
            catch (Exception e) { SpeedPart.Log.LogError("Export on demand: " + e); }
        }
    }
}
