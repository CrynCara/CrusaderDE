using System.Diagnostics;
using System.Threading;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    /// <summary>
    /// The simulation thread reads the mouse only at the start of a step. When a click waits to be read and no step is queued, one step is
    /// queued at once, and the next step of the game's timer is left out in exchange. The number of steps per second does not change.
    /// </summary>
    public static class EarlyTick
    {
        public static volatile bool Enabled = true;
        /// <summary>Also react to key presses, not only to mouse clicks.</summary>
        public static volatile bool Keys = true;
        private static AccessTools.FieldRef<Director, int> _queued;
        private static AccessTools.FieldRef<Director, bool> _running;
        private static AccessTools.FieldRef<EditorDirector, int> _left;
        private static AccessTools.FieldRef<EditorDirector, bool> _rightDown, _rightUp;
        /// <summary>Longest time the picture waits for the early step, so that its result is in the same frame. 0 = never.</summary>
        public static volatile int WaitMs = 6;
        private static AccessTools.FieldRef<Director, bool> _inEngine;
        private static System.Action<Director> _draw;
        internal static long Steps, Redraws;
        private static int _borrowed; // steps queued early and not yet left out (0 or 1)

        internal static void Install(Harmony h)
        {
            _queued = AccessTools.FieldRefAccess<Director, int>("FramesToProcess");
            _running = AccessTools.FieldRefAccess<Director, bool>("engineRunning");
            _inEngine = AccessTools.FieldRefAccess<Director, bool>("InEngine");
            _left = AccessTools.FieldRefAccess<EditorDirector, int>("leftMouseStateForEngine");
            _rightDown = AccessTools.FieldRefAccess<EditorDirector, bool>("rightDownForEngine");
            _rightUp = AccessTools.FieldRefAccess<EditorDirector, bool>("rightUpForEngine");
            h.Patch(AccessTools.Method(typeof(EditorDirector), "Update"), postfix: new HarmonyMethod(typeof(EarlyTick), nameof(AfterInput)));
            _draw = (System.Action<Director>)System.Delegate.CreateDelegate(typeof(System.Action<Director>), AccessTools.Method(typeof(Director), "Update"));
            h.Patch(AccessTools.Method(typeof(Director), "MyFixedUpdate"), prefix: new HarmonyMethod(typeof(EarlyTick), nameof(BeforeTimer)));
        }

        // Unity main thread, after the game has read the mouse for this frame.
        private static void AfterInput(EditorDirector __instance)
        {
            InputPart.EveryFrame();
            if (!Enabled) return;
            int left = _left(__instance);
            // 1 = pressed and 3 = released wait to be read; 2 = held is no new event. Keys: hotkeys act on the next step as well.
            if (left != 1 && left != 3 && !_rightDown(__instance) && !_rightUp(__instance) && !(Keys && UnityEngine.Input.anyKeyDown)) return;
            var d = Director.instance;
            if (d == null || !_running(d) || d.Paused || d.MultiplayerGame || _queued(d) > 0) return;
            if (Interlocked.CompareExchange(ref _borrowed, 1, 0) != 0) return;
            Interlocked.Increment(ref _queued(d));
            Interlocked.Increment(ref Steps);
            DrawNow(d);
        }

        // Unity main thread. The game has already drawn this frame when it reads the mouse, so the result of the click would show one
        // frame later. The step runs on its own thread; wait for it (never longer than WaitMs) and let the game draw once more.
        private static void DrawNow(Director d)
        {
            int ms = WaitMs;
            if (ms <= 0) return;
            var sw = Stopwatch.StartNew();
            while (_queued(d) > 0 || _inEngine(d))
            {
                if (sw.ElapsedMilliseconds >= ms) return;
                Thread.Sleep(0);
            }
            _draw(d);
            Redraws++;
        }

        /// <summary>Queue one step now (borrowed from the timer) unless one is queued or already borrowed. Any thread.</summary>
        internal static void QueueStep(Director d)
        {
            if (_queued(d) > 0) return;
            if (Interlocked.CompareExchange(ref _borrowed, 1, 0) != 0) return;
            Interlocked.Increment(ref _queued(d));
        }

        // Timer thread. Returning false leaves out this step.
        private static bool BeforeTimer(Director __instance)
        {
            if (_borrowed == 0) return true;
            if (!_running(__instance) || __instance.MultiplayerGame) { _borrowed = 0; return true; }
            if (__instance.Paused) return true;
            return Interlocked.Exchange(ref _borrowed, 0) == 0;
        }
    }
}
