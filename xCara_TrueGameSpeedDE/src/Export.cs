// Display export on demand and minimap decoupling (0.4.0; replaces Minimap.cs of 0.3.0).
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
// not active (speed <= 90, multiplayer). Hidden steps are simulated in full and only skip the export. The minimap is drawn on shown
// steps only, at most every MinimapMs; a hidden step's buffer refers to the minimap drawn last (no copy).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HarmonyLib;

namespace xCara.TrueGameSpeedDE
{
    internal static unsafe class Export
    {
        private const int FrameStartCall = 0x8688a, FrameStartFn = 0x1a3ee0, MemcpyFn = 0x1a8ee0;
        private const int ViewCall = 0x86a68, ViewFn = 0x41d60;
        private const int DiffCall = 0x86ab2, DiffFn = 0x19d430;
        private const int MinimapCall = 0x86b9b, MinimapFn = 0xf5a40;

        // switches (may change while the game runs: SetProfile)
        internal static bool OnDemand, MinimapOn, OnlySpectator;
        internal static int MinimapMs, MaxHiddenMs;
        private static bool _patchMinimap, _patchExport;

        internal static volatile int FrameNo;      // advanced by the main thread once per Director.Update
        internal static volatile bool Force = true; // export the next step in any case
        internal static bool StepShown = true;     // simulation thread: the step being computed exports its display
        private static int _shownFrame = -1;
        private static byte* _skipExport, _skipMinimap;
        private static bool _tried, _okExport, _okMinimap;
        private static long _lastDraw, _lastShown;
        private static byte[] _latest;
        internal static long Drawn, SkippedDraw, Shown, Hidden;
        private static readonly List<byte[]> Arrays = new List<byte[]>();
        private static AccessTools.FieldRef<MemoryBuffers, List<MemoryBuffers.MemBuffer>> _pool;
        private static AccessTools.FieldRef<GameMap, byte[]> _lastRadar;

        internal static bool ExportPatched => _okExport;

        internal static void Install(Harmony h, bool patchMinimap, bool patchExport)
        {
            _patchMinimap = patchMinimap; _patchExport = patchExport;
            _pool = AccessTools.FieldRefAccess<MemoryBuffers, List<MemoryBuffers.MemBuffer>>("bufferPool");
            _lastRadar = AccessTools.FieldRefAccess<GameMap, byte[]>("lastRadarMap");
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.getFreeBuffer)), postfix: new HarmonyMethod(typeof(Export), nameof(FreePostfix)) { priority = Priority.Last });
        }

        // Simulation thread, between buffer selection and DLL_RunTick.
        private static void FreePostfix(bool writing, MemoryBuffers.MemBuffer __result)
        {
            if (!writing || __result == null) return;
            if (!_tried) { _tried = true; Patch(); }
            if (!_okExport && !_okMinimap) { StepShown = true; return; }
            Director d = Director.instance;
            bool active = Plugin.ActiveRate(d);
            long now = Stopwatch.GetTimestamp();
            bool show = true;
            if (_okExport)
            {
                if (active && OnDemand && !Force && !d.Paused && !(OnlySpectator && !Spectator()))
                    show = FrameNo != _shownFrame || (now - _lastShown) * 1000 >= (long)MaxHiddenMs * Stopwatch.Frequency;
                *_skipExport = show ? (byte)0 : (byte)1;
                if (show) { _lastShown = now; _shownFrame = FrameNo; Force = false; Shown++; } else Hidden++;
            }
            StepShown = show;
            if (!_okMinimap) return;
            byte[] r = __result.radarMap;
            if (r == null) { *_skipMinimap = 0; return; }
            bool draw = !active || !MinimapOn || MinimapMs <= 0 || _latest == null || _latest.Length != r.Length
                        || (show && (now - _lastDraw) * 1000 >= (long)MinimapMs * Stopwatch.Frequency);
            if (draw)
            {
                byte[] a = PickFree(__result, r);
                if (!ReferenceEquals(a, r)) __result.radarMap = a;
                *_skipMinimap = 0; _lastDraw = now; _latest = a; Drawn++;
            }
            else
            {
                __result.radarMap = _latest;
                *_skipMinimap = 1; SkippedDraw++;
            }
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

        private static bool InUse(byte[] a, MemoryBuffers.MemBuffer self, List<MemoryBuffers.MemBuffer> pool, byte[] last)
        {
            if (ReferenceEquals(a, last)) return true;
            for (int i = 0; i < pool.Count; i++)
            {
                var b = pool[i];
                if (b != null && !ReferenceEquals(b, self) && ReferenceEquals(b.radarMap, a) && (b.locked || b.gotData)) return true;
            }
            return false;
        }

        private static byte[] PickFree(MemoryBuffers.MemBuffer self, byte[] own)
        {
            var pool = _pool(MemoryBuffers.instance);
            byte[] last = GameMap.instance != null ? _lastRadar(GameMap.instance) : null;
            if (Arrays.Count == 0 || Arrays[0].Length != own.Length)
            {
                Arrays.Clear();
                for (int i = 0; i < pool.Count; i++) { var m = pool[i]?.radarMap; if (m != null && m.Length == own.Length && !Arrays.Contains(m)) Arrays.Add(m); }
            }
            if (!Arrays.Contains(own)) Arrays.Add(own);
            if (!InUse(own, self, pool, last)) return own;
            foreach (var a in Arrays) if (!InUse(a, self, pool, last)) return a;
            var n = new byte[own.Length];
            Arrays.Add(n);
            return n;
        }

        private static void Patch()
        {
            try
            {
                if (!_patchMinimap && !_patchExport) return;
                if (!Native.Init()) return;
                if (_patchMinimap)
                {
                    _skipMinimap = Native.NewFlag();
                    _okMinimap = Native.Redirect(MinimapCall, MinimapFn, _skipMinimap, null);
                    if (_okMinimap) Plugin.Log.LogInfo("Minimap: call 0x86b9b redirected.");
                    else Plugin.Log.LogWarning("Minimap: call site does not match this build - off, nothing changed.");
                }
                if (_patchExport)
                {
                    // all three or none
                    if (Native.Matches(FrameStartCall, FrameStartFn) && Native.Matches(ViewCall, ViewFn) && Native.Matches(DiffCall, DiffFn))
                    {
                        _skipExport = Native.NewFlag();
                        bool ok = Native.Redirect(FrameStartCall, FrameStartFn, _skipExport, Native.FrameStartLite(MemcpyFn))
                                  && Native.Redirect(ViewCall, ViewFn, _skipExport, null)
                                  && Native.Redirect(DiffCall, DiffFn, _skipExport, null);
                        // If one redirect failed the flag is simply never set: every site then runs the original function.
                        _okExport = ok;
                        if (ok) Plugin.Log.LogInfo("Export on demand: calls 0x8688a/0x86a68/0x86ab2 redirected.");
                        else Plugin.Log.LogWarning("Export on demand: redirect failed - off.");
                    }
                    else Plugin.Log.LogWarning("Export on demand: call sites do not match this build - off, nothing changed.");
                }
            }
            catch (Exception e) { Plugin.Log.LogError("Native patch: " + e); }
        }
    }
}
