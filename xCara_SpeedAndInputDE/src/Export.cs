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
// 0.4.4: above speed 90 MinimapMs follows the screen: 1000 / min(MinimapMaxFps, refresh rate) ms (MinimapMaxFps 0 = MinimapEveryMs).
// At speed <= 90 (MinimapDecoupleUpTo90) the minimap is drawn every MinimapLowTicks steps: a unit at full speed (knight, horse
// archer) needs 16 steps per tile, and one tile is one minimap pixel (measured 17.12.2026), so nothing visible is lost. A camera
// move (zoomed-in minimap = section around the camera; the view frame) draws at once, at most once per screen frame.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    internal static unsafe class Export
    {
        private const int FrameStartCall = 0x8688a, FrameStartFn = 0x1a3ee0, MemcpyFn = 0x1a8ee0;
        private const int ViewCall = 0x86a68, ViewFn = 0x41d60;
        private const int DiffCall = 0x86ab2, DiffFn = 0x19d430;
        private const int MinimapCall = 0x86b9b, MinimapFn = 0xf5a40;
        private const int MapRotation = 0x60ad40c; // read by the minimap function itself to select its walk

        // switches (may change while the game runs: SetProfile)
        internal static bool OnDemand, MinimapOn, OnlySpectator;
        internal static bool MinimapLow;           // also at speed <= 90 in single player (off by default, see README "Speed 90 and below")
        internal static int MinimapMs, MaxHiddenMs, MinimapMaxFps, MinimapLowTicks = 16;
        internal static volatile int RefreshRate = 60;   // main thread: Screen.currentResolution.refreshRate
        private static int _stepsSinceDraw, _camX = int.MinValue, _camY;
        private static int IntervalMs => MinimapMaxFps > 0 ? (int)Math.Ceiling(1000.0 / Math.Max(1, Math.Min(MinimapMaxFps, RefreshRate > 0 ? RefreshRate : 60))) : MinimapMs;
        private static bool _patchMinimap, _patchExport;

        internal static volatile int FrameNo;      // advanced by the main thread once per Director.Update
        internal static volatile bool Force = true; // export the next step in any case
        internal static bool StepShown = true;     // simulation thread: the step being computed exports its display
        private static int _shownFrame = -1;
        private static byte* _skipExport, _skipMinimap;
        private static bool _tried, _okExport, _okMinimap;
        private static long _lastDraw, _lastShown;
        private static byte[] _latest;
        private static int _radarWidth, _rotation = -1;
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
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.returnBuffer)), prefix: new HarmonyMethod(typeof(Export), nameof(ReturnPrefix)) { priority = Priority.First });
        }

        // Simulation thread, between buffer selection and DLL_RunTick.
        private static void FreePostfix(bool writing, MemoryBuffers.MemBuffer __result)
        {
            if (!writing || __result == null) return;
            if (!_tried) { _tried = true; Patch(); }
            if (!_okExport && !_okMinimap) { StepShown = true; return; }
            Director d = Director.instance;
            bool active = SpeedPart.ActiveRate(d);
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
            bool mapActive = active || (MinimapLow && SpeedPart.LowRate(d));
            // The row length of the picture is the minimap size: after a zoom change the old picture must not be shown again.
            int width = GameMap.instance != null ? GameMap.instance.RadarMapWidth : 0;
            bool resized = width != _radarWidth; _radarWidth = width;
            // After a map rotation the old picture and the old click table are worthless: draw at once (the DLL's rotation, 0/2/4/6).
            int rotation = *(int*)(Native.Dll + MapRotation);
            bool rotated = rotation != _rotation; _rotation = rotation;
            bool low = !active;   // mapActive without active = speed <= 90 with MinimapDecoupleUpTo90
            int cx = GameMap.instance != null ? GameMap.instance.ScreenCentreTileX : 0, cy = GameMap.instance != null ? GameMap.instance.ScreenCentreTileY : 0;
            bool moved = cx != _camX || cy != _camY;
            int iv = IntervalMs;
            bool frameDue = (now - _lastDraw) * 1000 >= (long)Math.Ceiling(1000.0 / Math.Max(1, RefreshRate > 0 ? RefreshRate : 60)) * Stopwatch.Frequency;
            _stepsSinceDraw++;
            bool due = low ? (MinimapLowTicks <= 1 || _stepsSinceDraw >= MinimapLowTicks || (moved && frameDue))
                           : (iv <= 0 || (show && ((now - _lastDraw) * 1000 >= (long)iv * Stopwatch.Frequency || (moved && frameDue))));
            bool draw = !mapActive || resized || rotated || d.Paused || !MinimapOn || _latest == null || _latest.Length != r.Length || due;
            if (draw) { _camX = cx; _camY = cy; _stepsSinceDraw = 0; }
            if (draw)
            {
                byte[] a = PickFree(__result, r);
                if (!ReferenceEquals(a, r)) __result.radarMap = a;
                _before = _latest; _beforeDraw = _lastDraw; if (mapActive) Mark(__result, a, width); else _marked = null;
                *_skipMinimap = 0; _lastDraw = now; _latest = a; Drawn++;
            }
            else
            {
                __result.radarMap = _latest;
                *_skipMinimap = 1; SkippedDraw++;
            }
        }

        // Another mod may leave out our draw (its own minimap interval at the entry of 0xf5a40). The array then still holds an older
        // picture, and the following steps would show it as the newest one. So one pixel is marked before the step; if the mark is still
        // there afterwards nothing was drawn: keep the previous picture and ask again at the next step.
        private const uint NotDrawn = 0x00030201; // alpha 0, the minimap writes opaque pixels
        private static MemoryBuffers.MemBuffer _marked;
        private static byte[] _before;
        private static long _beforeDraw;
        private static int _markAt;
        internal static long Refused;

        private static void Mark(MemoryBuffers.MemBuffer buffer, byte[] a, int width)
        {
            _marked = null;
            if (width <= 0 || a.Length < width * width * 4) return;
            _markAt = (width / 2 * width + width / 2) * 4;
            fixed (byte* p = a) *(uint*)(p + _markAt) = NotDrawn;
            _marked = buffer;
        }

        // Simulation thread, first of all hooks on returnBuffer: the step is computed, the buffer not yet handed over.
        private static void ReturnPrefix(MemoryBuffers.MemBuffer __0)
        {
            if (_marked == null || !ReferenceEquals(__0, _marked)) return;
            _marked = null;
            byte[] a = __0.radarMap;
            if (a == null || a.Length < _markAt + 4) return;
            fixed (byte* p = a)
            {
                if (*(uint*)(p + _markAt) != NotDrawn) return;
                *(uint*)(p + _markAt) = 0xFF000000;
            }
            Refused++;
            if (_before == null || _before.Length != a.Length) return;
            __0.radarMap = _latest = _before;
            _lastDraw = _beforeDraw;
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
                    if (_okMinimap) SpeedPart.Log.LogInfo("Minimap: call 0x86b9b redirected.");
                    else SpeedPart.Log.LogWarning("Minimap: call site does not match this build - off, nothing changed.");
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
                        if (ok) SpeedPart.Log.LogInfo("Export on demand: calls 0x8688a/0x86a68/0x86ab2 redirected.");
                        else SpeedPart.Log.LogWarning("Export on demand: redirect failed - off.");
                    }
                    else SpeedPart.Log.LogWarning("Export on demand: call sites do not match this build - off, nothing changed.");
                }
            }
            catch (Exception e) { SpeedPart.Log.LogError("Native patch: " + e); }
        }
    }
}
