using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using UnityEngine.LowLevel;

namespace xCara.SpeedAndInputDE
{
    /// <summary>
    /// 1. Wait at frame start: GameMap.ApplyRadarMap (called in the middle of Director.Update) uploads the minimap with
    ///    Texture2D.Apply(), which blocks until the previous picture has been presented (about 13 ms at 59 FPS). Everything after it in
    ///    the frame, including EditorDirector.Update that reads the click, is that much older. The upload is moved to the start of the
    ///    next frame, so the wait happens there and the frame's own work runs right before the picture is handed to the graphics card.
    ///    The minimap is one frame later.
    /// 2. Click at frame start / from Windows: a left click is given to the game engine at once (frame start, or already when Windows
    ///    reports it through a low level mouse hook) and the next simulation step is started, so the step runs during the wait.
    ///    Only when the mouse did not move since the last frame, is not over the interface, and the game is selecting or placing a
    ///    building. The duplicate click that EditorDirector.Update reads afterwards is ignored.
    /// 3. Director.Update waits (at most SameFrameMs) for that step, so its result is drawn in the same frame.
    /// </summary>
    public static class FrameStart
    {
        public static volatile bool MoveWait = true, EarlyClick = true, OsHook = true;

        private static AccessTools.FieldRef<GameMap, byte[]> _lastRadar;
        private static AccessTools.FieldRef<GameMap, Texture2D> _radarTex;
        private static AccessTools.FieldRef<Director, int> _queued;
        private static AccessTools.FieldRef<Director, bool> _running, _inEngine;
        private static AccessTools.FieldRef<EditorDirector, int> _left;
        private static AccessTools.FieldRef<EditorDirector, bool> _overUI, _ignoreDown;
        private static AccessTools.FieldRef<EditorDirector, DateTime> _ignoreDownUntil;
        /// <summary>Another mod patches updateLeftMouseStateForEngine, i.e. it may claim or reject a click. Then no click is handed over early.</summary>
        private static volatile bool _otherOwner;
        private static int _nextOwnerCheck;
        private static AccessTools.FieldRef<EditorDirector, int[]> _onScreen;
        private static bool _atFrameStart;
        [ThreadStatic] private static bool _ownCall;
        private static long _swallowUntil;
        private static volatile bool _handedOver; // a click was given to the engine and its step is not drawn yet
        private static int[] _cachedOnScreen;
        private static volatile int _lastX = -9999, _lastY = -9999;
        internal static long HandedOver, FromHook;

        private struct Marker { }

        internal static void Install(Harmony h)
        {
            _lastRadar = AccessTools.FieldRefAccess<GameMap, byte[]>("lastRadarMap");
            _radarTex = AccessTools.FieldRefAccess<GameMap, Texture2D>("radarTexture");
            _queued = AccessTools.FieldRefAccess<Director, int>("FramesToProcess");
            _running = AccessTools.FieldRefAccess<Director, bool>("engineRunning");
            _inEngine = AccessTools.FieldRefAccess<Director, bool>("InEngine");
            _left = AccessTools.FieldRefAccess<EditorDirector, int>("leftMouseStateForEngine");
            _overUI = AccessTools.FieldRefAccess<EditorDirector, bool>("overNoesisUI");
            _ignoreDown = AccessTools.FieldRefAccess<EditorDirector, bool>("ignoreNextMouseDown");
            _ignoreDownUntil = AccessTools.FieldRefAccess<EditorDirector, DateTime>("ignoreNextMouseDownTime");
            _onScreen = AccessTools.FieldRefAccess<EditorDirector, int[]>("onScreenChimpsList");
            h.Patch(AccessTools.Method(typeof(GameMap), "ApplyRadarMap"), prefix: new HarmonyMethod(typeof(FrameStart), nameof(RadarPrefix)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), "updateLeftMouseStateForEngine"), prefix: new HarmonyMethod(typeof(FrameStart), nameof(LeftStatePrefix)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), "Update"), postfix: new HarmonyMethod(typeof(FrameStart), nameof(AfterEditorUpdate)));
            h.Patch(AccessTools.Method(typeof(Director), "Update"), prefix: new HarmonyMethod(typeof(FrameStart), nameof(BeforeDraw)));
            // after Unity has read the input of the frame
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            for (int i = 0; i < loop.subSystemList.Length; i++)
            {
                if (loop.subSystemList[i].type != typeof(UnityEngine.PlayerLoop.EarlyUpdate)) continue;
                var subs = new System.Collections.Generic.List<PlayerLoopSystem>(loop.subSystemList[i].subSystemList);
                subs.Add(new PlayerLoopSystem { type = typeof(Marker), updateDelegate = OnFrameStart });
                loop.subSystemList[i].subSystemList = subs.ToArray();
                PlayerLoop.SetPlayerLoop(loop);
                break;
            }
            if (OsHook) Hook.Start();
        }

        private static bool InGame(out Director d)
        {
            d = Director.instance;
            return d != null && _running(d) && FatControler.currentScene == global::Enums.SceneIDS.ActualMainGame;
        }

        // ---- frame start (main thread) ----
        private static void OnFrameStart()
        {
            try
            {
                if (!InGame(out var d)) return;
                if (EarlyClick && EarlyTick.Enabled && !_handedOver && Input.GetMouseButtonDown(0))
                {
                    var p = Input.mousePosition;
                    TryHandOver((int)p.x, Screen.height - (int)p.y, false);
                }
                if (!MoveWait) return;
                var gm = GameMap.instance;
                if (gm == null) return;
                _atFrameStart = true;
                try
                {
                    if (_lastRadar(gm) != null) gm.ApplyRadarMap();
                    else _radarTex(gm)?.Apply(); // no new minimap: upload anyway, so that the wait is here in every frame
                }
                finally { _atFrameStart = false; }
            }
            catch (Exception e) { InputPart.Log.LogError("FrameStart: " + e.Message); MoveWait = false; }
        }

        private static bool RadarPrefix() => !MoveWait || _atFrameStart || !InGame(out _);

        // ---- hand a left click to the engine (main thread or hook thread) ----
        internal static bool TryHandOver(int clientX, int clientY, bool fromHook)
        {
            try
            {
                if (!EarlyTick.Enabled || !EarlyClick || _handedOver || _otherOwner) return false;
                if (!InGame(out var d) || d.Paused || d.MultiplayerGame || d.EngineFrameRate > 90) return false;
                var ed = EditorDirector.instance; var mc = MainControls.instance;
                if (ed == null || mc == null || _overUI(ed) || _left(ed) != 0) return false;
                // The game drops this press itself (double click in the load/save window).
                if (_ignoreDown(ed) && _ignoreDownUntil(ed) > DateTime.UtcNow) return false;
                int act = mc.CurrentAction;
                if (act != 0 && act != 5) return false;
                if (Math.Abs(clientX - _lastX) > 2 || Math.Abs(clientY - _lastY) > 2) return false;
                if (act == 0 && _cachedOnScreen != null) _onScreen(ed) = _cachedOnScreen;
                _handedOver = true;
                _ownCall = true;
                try { ed.updateLeftMouseStateForEngine(1); } finally { _ownCall = false; }
                Volatile.Write(ref _swallowUntil, Stopwatch.GetTimestamp() + Stopwatch.Frequency / 4);
                EarlyTick.QueueStep(d);
                Interlocked.Increment(ref HandedOver);
                if (fromHook) Interlocked.Increment(ref FromHook);
                return true;
            }
            catch { return false; }
        }

        // The game reads the same click again in EditorDirector.Update: ignore that duplicate.
        private static bool LeftStatePrefix(int state)
        {
            if (state != 1 || _ownCall) return true;
            long until = Volatile.Read(ref _swallowUntil);
            if (until != 0 && Stopwatch.GetTimestamp() < until) { Volatile.Write(ref _swallowUntil, 0); return false; }
            return true;
        }

        private static void AfterEditorUpdate()
        {
            try
            {
                // The game has seen this press now. Whether it used or rejected it: the next press is a new one and must not be ignored.
                if (Input.GetMouseButtonDown(0)) Volatile.Write(ref _swallowUntil, 0);
                if (Time.frameCount >= _nextOwnerCheck) { _nextOwnerCheck = Time.frameCount + 120; CheckOtherOwner(); }
                var p = Input.mousePosition;
                _lastX = (int)p.x; _lastY = Screen.height - (int)p.y;
                if (EarlyClick && EarlyTick.Enabled && InGame(out _) && MainControls.instance != null && MainControls.instance.CurrentAction == 0 && GameMap.instance != null)
                {
                    int[] under = null; int depth = -1;
                    _cachedOnScreen = GameMap.instance.grabTroopsOnScreen(Vector2.zero, new Vector2(Screen.width, Screen.height), ref under, Vector2.zero, ref depth);
                }
            }
            catch { }
        }

        // A mod that patches updateLeftMouseStateForEngine decides on the main thread whether a click belongs to it (for example placing
        // buildings by dragging). An early hand-over, above all from the hook thread, would get past that decision.
        private static void CheckOtherOwner()
        {
            if (_otherOwner) return;
            var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(EditorDirector), "updateLeftMouseStateForEngine"));
            if (info == null) return;
            foreach (string owner in info.Owners)
            {
                if (owner == Plugin.Guid) continue;
                _otherOwner = true;
                InputPart.Log.LogInfo("ClickAtFrameStart/ClickFromWindows off: " + owner + " handles clicks itself. EarlyTick and SameFrameMs stay active.");
                return;
            }
        }

        // Director.Update: wait for the step of a handed over click, then draw it in this frame.
        private static void BeforeDraw(Director __instance)
        {
            if (!_handedOver) return;
            _handedOver = false;
            int ms = EarlyTick.WaitMs;
            if (ms <= 0) return;
            var sw = Stopwatch.StartNew();
            while ((_queued(__instance) > 0 || _inEngine(__instance)) && sw.ElapsedMilliseconds < ms) Thread.Sleep(0);
        }

        // ---- low level mouse hook: sees the click when Windows does, not at the next frame start ----
        private static class Hook
        {
            private delegate IntPtr LLProc(int nCode, IntPtr wParam, IntPtr lParam);
            [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
            [StructLayout(LayoutKind.Sequential)] private struct MSLL { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
            [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public POINT pt; }
            private delegate bool EnumProc(IntPtr h, IntPtr l);
            [DllImport("user32")] private static extern IntPtr SetWindowsHookExW(int id, LLProc proc, IntPtr mod, uint tid);
            [DllImport("user32")] private static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
            [DllImport("user32")] private static extern int GetMessageW(out MSG m, IntPtr h, uint a, uint b);
            [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string n);
            [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
            [DllImport("user32")] private static extern IntPtr WindowFromPoint(POINT p);
            [DllImport("user32")] private static extern IntPtr GetAncestor(IntPtr h, uint f);
            [DllImport("user32")] private static extern bool ScreenToClient(IntPtr h, ref POINT p);
            [DllImport("user32")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
            [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
            [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder sb, int n);
            private static LLProc _proc; private static IntPtr _hook, _wnd;

            [DllImport("user32")] private static extern bool UnhookWindowsHookEx(IntPtr h);
            [DllImport("user32")] private static extern bool PostThreadMessageW(uint tid, uint msg, IntPtr w, IntPtr l);
            [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
            private static uint _tid; private static volatile bool _stop;

            // The hook thread sits in GetMessageW, a native call the runtime cannot interrupt. Left there, the game process never ends:
            // at exit Mono waits for every managed thread, background ones included. So the thread is told to leave its loop when the game quits.
            internal static void Stop()
            {
                _stop = true;
                if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
                if (_tid != 0) PostThreadMessageW(_tid, 0x0012, IntPtr.Zero, IntPtr.Zero); // WM_QUIT ends GetMessageW with 0
            }

            internal static void Start() { UnityEngine.Application.quitting += Stop; new Thread(Run) { IsBackground = true, Name = "ResponsiveInput-Hook", Priority = System.Threading.ThreadPriority.Highest }.Start(); }

            private static void Run()
            {
                _tid = GetCurrentThreadId();
                _proc = Proc;
                _hook = SetWindowsHookExW(14, _proc, GetModuleHandleW(null), 0);
                if (_hook == IntPtr.Zero) { InputPart.Log.LogWarning("Mouse hook not available."); return; }
                while (!_stop && GetMessageW(out _, IntPtr.Zero, 0, 0) > 0) { }
            }

            private static IntPtr Window()
            {
                if (_wnd != IntPtr.Zero) return _wnd;
                uint me = (uint)Process.GetCurrentProcess().Id;
                EnumWindows((h, l) =>
                {
                    GetWindowThreadProcessId(h, out uint pid);
                    if (pid != me) return true;
                    var sb = new StringBuilder(64); GetClassNameW(h, sb, 64);
                    if (sb.ToString() != "UnityWndClass") return true;
                    _wnd = h; return false;
                }, IntPtr.Zero);
                return _wnd;
            }

            private static IntPtr Proc(int nCode, IntPtr wParam, IntPtr lParam)
            {
                if (nCode >= 0 && (int)wParam == 0x0201 && OsHook && EarlyClick && EarlyTick.Enabled)
                {
                    try
                    {
                        var s = (MSLL)Marshal.PtrToStructure(lParam, typeof(MSLL));
                        IntPtr w = Window();
                        if (w != IntPtr.Zero && GetForegroundWindow() == w && GetAncestor(WindowFromPoint(s.pt), 2) == w)
                        {
                            var p = s.pt; ScreenToClient(w, ref p);
                            TryHandOver(p.x, p.y, true);
                        }
                    }
                    catch { }
                }
                return CallNextHookEx(_hook, nCode, wParam, lParam);
            }
        }
    }
}
