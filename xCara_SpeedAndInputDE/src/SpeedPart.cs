// Speed part of Speed & Input (xCara), formerly True Game Speed - BepInEx plugin for Stronghold Crusader: Definitive Edition.
// History: 0.3.0 combined the clock credit and the buffer parts described below with:
//  f) Create the extra buffers only at the first speed > 90 (main thread, list with capacity reserved up front);
//     saves ~330 MB as long as the game is only played at normal speed.
//  g) FrameBudgetMs: the buffer loop in Director.Update ends once the frame has taken this long (0 = off).
//  h) Gaps for the Unity thread outside the engine lock (MinUnityFps, GapEveryMs).
//
// Goal: a game speed setting above 90 should really arrive, without changing the simulation.
// At speed <= 90, in multiplayer and with Enabled = false everything stays vanilla (all hooks pass through).
//
// Causes in the game code (Assembly-CSharp, decompiled):
//  1. Director.MyFixedUpdate (System.Threading.Timer) queues exactly ONE step per tick (FramesToProcess++).
//     Mono's timer truncates the period to whole ms (Change(TimeSpan,TimeSpan) -> (long)TotalMilliseconds), schedules the
//     next run from "now" instead of from the due time (next_run = now + period, drift) and waits with
//     WaitOne(ms) - that is, with the Windows timer resolution (without timeBeginPeriod ~15.6 ms, about 64 ticks/s).
//  2. EngineInterface.run takes one of the 6 MemoryBuffers for every step; if none is free, the step is
//     dropped (FramesToProcess has already been decremented). Buffers are only freed in Director.Update
//     (main thread), at most 3 per frame -> upper limit 3 x frame rate.
//
// Remedy (only at speed > 90):
//  a) Step credit by the clock (Stopwatch) instead of "one step per tick": per tick as many steps as have become due
//     since the speed level started (with a backlog cap, so that no burst follows after a stall).
//  b) More buffers (ExtraBuffers), and Director.Update processes all finished ones per frame (instead of at most 3).
//  c) No buffer free -> give the step back instead of dropping it, then wait briefly (outside the engine lock).
//  d) Optional: Windows timer resolution 1 ms and no power throttling (EcoQoS) for this process.
//  e) HUD update (NoesisGUIUpdateChecksInGame) once per frame instead of once per buffer.
//
// 0.4.0 added the following parts, see README.md:
//  i) Merge.cs   records of several steps go into one buffer for the main thread (lifts the limit "buffers x frame rate")
//  j) Export.cs  display export (map section, object lists, minimap) only for shown steps, one per frame
//  k) State.cs   build PlayState only for shown steps and when watched fields changed; reuse the result array
//  l) timer period at least 1 ms (a precaution; the timer did not fail in the measurements)
//  m) Optional: the simulation thread credits itself with due steps, thread priority
// Every part has its own switch; SetProfile switches them while the game runs, for comparison measurements.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    /// <summary>Speed part (formerly True Game Speed 0.4.4), started by <see cref="Plugin"/>.</summary>
    public static class SpeedPart
    {
        internal const string Guid = Plugin.Guid;
        internal const string P = "[Speed] ";
        private const int VanillaBuffers = 6;
        private static ManualLogSource _log;
        internal static ManualLogSource Log => _log;

        // Settings
        private static bool _enabled, _credit, _drainAll, _noDrop, _timerRes, _noThrottle, _diag, _uiOnce;
        private static int _extraBuffers, _backlogMs, _waitMs, _diagSeconds, _perFrame, _budgetMs;
        private static bool _lazy, _gate, _selfCredit, _noExtra;
        private static int _minTimerMs, _cfgGapEveryMs;
        private static ThreadPriority _simPrio = ThreadPriority.Normal, _prioNow = ThreadPriority.Normal;
        private static string _cfgProfile;
        internal static bool StepActive;   // simulation thread: the running step is in the active range (speed > 90, single player)
        internal static bool Diag => _diag;
        private static long cTimerClamp;
        private static int _minUnityFps, _gapEveryMs;
        private static long _updStart;

        // Fields of the game
        private static AccessTools.FieldRef<Director, int> _frames;
        private static AccessTools.FieldRef<Director, bool> _running, _paused, _mp;
        private static AccessTools.FieldRef<Director, double> _eft, _pending;
        private static AccessTools.FieldRef<Director, Timer> _timer;
        private static AccessTools.FieldRef<MemoryBuffers, List<MemoryBuffers.MemBuffer>> _pool;
        private static AccessTools.FieldRef<int> _frameId;

        // Credit
        private static readonly object CreditLock = new object();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static bool _wasActive;
        private static double _lastFps;
        private static long _anchor, _credited;

        // Counters (diagnostics)
        private static long cTimer, cCredit, cCapped, cExec, cDrop, cWaited, cRequeue, cRendered, cFrames, cTickTicks, cLockTicks;
        private static long cUpdTicks, cMapTicks, cUiTicks, cUiCalls, cUiSkipped, cBudgetStops;
        private static bool _inUpdate, _uiPending;
        [ThreadStatic] private static long _tLock;
        private static long _diagStart;
        private static bool _osTuned;

        internal static void Init(ConfigFile Config, ManualLogSource Logger, Harmony h)
        {
            _log = Logger;
            const string a = "Speed";
            _enabled = Config.Bind(a, "Enabled", true, "Hooks active at speed > 90. false = pure vanilla (diagnostics still count).").Value;
            _credit = Config.Bind(a, "ClockCredit", true, "Credit steps by the clock instead of one step per timer tick.").Value;
            _drainAll = Config.Bind(a, "DrainAllBuffers", true, "The main thread processes all finished buffers per frame instead of at most 3.").Value;
            _noDrop = Config.Bind(a, "NoDrop", true, "No buffer free -> wait instead of dropping the step.").Value;
            _extraBuffers = Config.Bind(a, "ExtraBuffers", 10, new ConfigDescription("Extra MemoryBuffers (~33 MB each), only used at speed > 90.", new AcceptableValueRange<int>(0, 58))).Value;
            _perFrame = Config.Bind(a, "MaxBuffersPerFrame", 0, new ConfigDescription("Process at most this many buffers per frame (0 = the whole pool).", new AcceptableValueRange<int>(0, 64))).Value;
            _backlogMs = Config.Bind(a, "BacklogMs", 100, new ConfigDescription("Largest backlog in ms of game time (at the current speed); the excess expires.", new AcceptableValueRange<int>(10, 2000))).Value;
            _waitMs = Config.Bind(a, "WaitMs", 30, new ConfigDescription("The simulation thread waits at most this long for a free buffer.", new AcceptableValueRange<int>(0, 500))).Value;
            _timerRes = Config.Bind(a, "TimerResolution1ms", true, "At speed > 90 request a Windows timer resolution of 1 ms (timeBeginPeriod).").Value;
            _noThrottle = Config.Bind(a, "NoPowerThrottling", true, "At speed > 90 switch off power throttling (EcoQoS, timer resolution in the background) for this process.").Value;
            _lazy = Config.Bind(a, "LazyBuffers", true, "Create the extra buffers only at the first speed > 90 (false = already at startup).").Value;
            _budgetMs = Config.Bind(a, "FrameBudgetMs", 0, new ConfigDescription("Process buffers in a frame only while the frame has been running for fewer than this many ms (0 = off).", new AcceptableValueRange<int>(0, 1000))).Value;
            _minUnityFps = Config.Bind(a, "MinUnityFps", 20, new ConfigDescription("At speed > 90: if the last Unity frame is older than 1/x s, the simulation pauses for 1 ms after the step (0 = off).", new AcceptableValueRange<int>(0, 120))).Value;
            _gapEveryMs = Config.Bind(a, "GapEveryMs", 15, new ConfigDescription("At speed > 90: if the simulation runs this many ms without idling, pause 1 ms outside the engine lock (0 = off).", new AcceptableValueRange<int>(0, 1000))).Value;
            _uiOnce = Config.Bind(a, "UiOncePerFrame", true, "At speed > 90 run the HUD update (NoesisGUIUpdateChecksInGame) once per frame instead of once per buffer.").Value;
            _gate = Config.Bind(a, "FreeBufferGate", false, "Credit only up to the number of free buffers (steps without a buffer are not queued at all; NoDrop stays as a safeguard).").Value;
            bool minimap = Config.Bind(a, "MinimapDecouple", true, "Do not redraw the minimap on every step (native patch in CrusaderDE.dll, checks the original bytes, otherwise off).").Value;
            int minimapMs = Config.Bind(a, "MinimapEveryMs", 50, new ConfigDescription("Used only with MinimapMaxFps = 0: draw the minimap at most every this many real ms above speed 90, only on shown steps (0 = every step).", new AcceptableValueRange<int>(0, 1000))).Value;
            _cfgMaxFps = Config.Bind(a, "MinimapMaxFps", 60, new ConfigDescription("Above speed 90 draw the minimap at most this many times per second, and never more often than the screen's refresh rate (0 = use MinimapEveryMs). At speed 1200 a unit at full speed moves one minimap pixel every 14 ms.", new AcceptableValueRange<int>(0, 240))).Value;
            _cfgLowTicks = Config.Bind(a, "MinimapEveryTicksUpTo90", 16, new ConfigDescription("With MinimapDecoupleUpTo90: draw the minimap every this many steps at speed 90 and below (16 = one pixel of a knight at full speed; 1 = every step). A camera move draws at once.", new AcceptableValueRange<int>(1, 200))).Value;
            int mergeSteps = Config.Bind(a, "MergeSteps", 128, new ConfigDescription("Merge the display records of up to this many steps into one buffer for the main thread (1 = off).", new AcceptableValueRange<int>(1, 1024))).Value;
            bool onDemand = Config.Bind(a, "ExportOnDemand", true, "Full display export (map section, object lists) only for shown steps, one per Unity frame (native patch, checks the original bytes, otherwise off).").Value;
            int maxHiddenMs = Config.Bind(a, "MaxHiddenMs", 50, new ConfigDescription("A full export again after this many real ms at the latest, even without a new frame.", new AcceptableValueRange<int>(5, 1000))).Value;
            bool onlySpec = Config.Bind(a, "ExportOnDemandOnlySpectator", true, "ExportOnDemand only in spectator mode. In a played game every step then stays exported, because the data under the mouse pointer comes from the export.").Value;
            bool lean = Config.Bind(a, "LeanState", true, "Build the game state (PlayState, > 100 KB per step) only for shown steps and when a watched field changed; otherwise a shallow copy of the last one.").Value;
            _cfgMinimapLow = Config.Bind(a, "MinimapDecoupleUpTo90", true, "MinimapDecouple also at speed 90 and below (single player only): the minimap is drawn every MinimapEveryTicksUpTo90 steps instead of on every step. Saves 5-7 ms per step on an 800 map with a zoomed-out minimap.").Value;
            bool thin = Config.Bind(a, "ThinSound", false, "Leave out sounds (record type 16) of steps that are not shown. Off = every sound arrives.").Value;
            _selfCredit = Config.Bind(a, "SimSelfCredit", false, "The simulation thread credits itself with due steps after every step (independent of the timer tick).").Value;
            _simPrio = Config.Bind(a, "SimThreadPriority", ThreadPriority.Normal, "Priority of the simulation thread at speed > 90 (Normal = unchanged).").Value;
            _minTimerMs = Config.Bind(a, "MinTimerMs", 1, new ConfigDescription("At speed > 90: timer period at least this many ms (0 = do not interfere).", new AcceptableValueRange<int>(0, 20))).Value;
            _cfgTriggers = Config.Bind(a, "SkipIdleTriggerScan", true, "Skip the Script Extender's trigger zone pass (all units, every step) while no zone exists, at every speed. Same result, about 5 % less simulation time on large maps.").Value;
            _cfgProfile = Config.Bind("Diagnostics", "Profile", "", "For measurements only: profile at startup (see SetProfile; empty = the settings above).").Value.Trim();
            _cfgMerge = mergeSteps; _cfgOnDemand = onDemand; _cfgLean = lean; _cfgMinimapMs = minimapMs; _cfgSelfCredit = _selfCredit; _cfgPrio = _simPrio; _cfgThin = thin; _cfgMinimap = minimap;
            _cfgGapEveryMs = _gapEveryMs;
            _cfgOnlySpec = onlySpec; Export.MaxHiddenMs = maxHiddenMs;
            ApplyConfig();
            _diag = Config.Bind("Diagnostics", "Enabled", false, "Log the counters regularly ('DIAG' lines).").Value;
            _diagSeconds = Config.Bind("Diagnostics", "Seconds", 60, new ConfigDescription("Interval between the DIAG lines in seconds.", new AcceptableValueRange<int>(1, 60))).Value;

            _frames = AccessTools.FieldRefAccess<Director, int>("FramesToProcess");
            _running = AccessTools.FieldRefAccess<Director, bool>("engineRunning");
            _paused = AccessTools.FieldRefAccess<Director, bool>("paused");
            _mp = AccessTools.FieldRefAccess<Director, bool>("multiplayerGame");
            _eft = AccessTools.FieldRefAccess<Director, double>("engineFrameTime");
            _pending = AccessTools.FieldRefAccess<Director, double>("pendingTimerChange");
            _timer = AccessTools.FieldRefAccess<Director, Timer>("fixedTimer");
            _pool = AccessTools.FieldRefAccess<MemoryBuffers, List<MemoryBuffers.MemBuffer>>("bufferPool");
            _frameId = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(MemoryBuffers), "commonFrameID"));

            if (_enabled)
            {
                State.Init();
                Export.Install(h, minimap, onDemand);
                Merge.Install(h);
                h.Patch(AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.run)), transpiler: M(nameof(RunTranspiler)));
                if (_cfgProfile.Length > 0) SetProfile(_cfgProfile);
            }
            if (_cfgTriggers) IdleTriggers.Install(h);
            h.Patch(AccessTools.Method(typeof(Director), "MyFixedUpdate"), prefix: M(nameof(TimerPrefix)));
            h.Patch(AccessTools.Method(typeof(Director), nameof(Director.SafeToSave)), prefix: M(nameof(SafeToSavePrefix)), finalizer: M(nameof(SafeToSaveFinalizer)));
            h.Patch(AccessTools.Method(typeof(Director), "Update"), prefix: M(nameof(UpdatePrefix)), transpiler: M(nameof(UpdateTranspiler)), postfix: M(nameof(UpdatePostfix)));
            h.Patch(AccessTools.Method(typeof(GameMap), nameof(GameMap.processTestMap)), prefix: M(nameof(StartTimer)), postfix: M(nameof(MapPostfix)));
            h.Patch(AccessTools.Method(typeof(FatControler), nameof(FatControler.NoesisGUIUpdateChecksInGame)), prefix: M(nameof(UiPrefix)), postfix: M(nameof(UiPostfix)));
            h.Patch(AccessTools.Method(typeof(FatControler), nameof(FatControler.NoesisGUIUpdateChecksComplete)), prefix: M(nameof(UiCompletePrefix)));
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.getFreeBuffer)), prefix: M(nameof(FreePrefix)));
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.getNextBufferToRender)), postfix: M(nameof(RenderPostfix)));
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.resetBuffers)), postfix: M(nameof(ResetPostfix)));
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.GenerateRadarBuffers)), postfix: M(nameof(RadarPostfix)));
            h.Patch(AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.run)), prefix: M(nameof(RunPrefix)), postfix: M(nameof(RunPostfix)));
            h.Patch(AccessTools.Constructor(typeof(MemoryBuffers)), postfix: M(nameof(CtorPostfix)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.preDLLCallActions)), prefix: M(nameof(PreDllPrefix)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.updateTick)), prefix: M(nameof(UpdateTickPrefix)));
            h.Patch(AccessTools.Method(typeof(Director), "runSimTickTest"), transpiler: M(nameof(LoopTranspiler)));
            if (MemoryBuffers.instance != null) { Reserve(MemoryBuffers.instance); if (!_lazy) AddBuffers(MemoryBuffers.instance, "on load"); }
            _log.LogInfo(P + "loaded: enabled=" + _enabled + " credit=" + _credit + " drainAll=" + _drainAll + " noDrop=" + _noDrop +
                         " extraBuffers=" + _extraBuffers + " backlogMs=" + _backlogMs + " timerRes=" + _timerRes + " noThrottle=" + _noThrottle + " gate=" + _gate + " minimap=" + minimap + "/" + minimapMs + "ms" +
                         " merge=" + Merge.MaxSteps + " onDemand=" + Export.OnDemand + " lean=" + State.Lean + " thinSound=" + Merge.ThinSound + " selfCredit=" + _selfCredit + " prio=" + _simPrio + " minTimerMs=" + _minTimerMs +
                         " minimapUpTo90=" + Export.MinimapLow);
        }

        // ---------- Switches / profiles ----------
        private static bool _cfgTriggers; private static int _cfgMaxFps, _cfgLowTicks;
        private static int _cfgMerge, _cfgMinimapMs; private static bool _cfgOnDemand, _cfgLean, _cfgSelfCredit, _cfgThin, _cfgMinimap, _cfgOnlySpec, _cfgMinimapLow; private static ThreadPriority _cfgPrio;

        private static void ApplyConfig()
        {
            Merge.MaxSteps = _cfgMerge; Export.OnDemand = _cfgOnDemand; State.Lean = _cfgLean; Export.MinimapMs = _cfgMinimapMs; Export.MinimapOn = _cfgMinimap;
            _selfCredit = _cfgSelfCredit; _simPrio = _cfgPrio; Merge.ThinSound = _cfgThin; _gapEveryMs = _cfgGapEveryMs; _noExtra = false;
            Export.OnlySpectator = _cfgOnlySpec;
            Export.MinimapLow = _cfgMinimapLow;
            IdleTriggers.On = true;
            Export.MinimapMaxFps = _cfgMaxFps; Export.MinimapLowTicks = _cfgLowTicks;
        }

        /// <summary>
        /// For comparison measurements: switches the parts while the game runs. Tokens joined by '+':
        /// cfg (the configured settings), tk03 (all 0.4.0 parts off, minimap every 8 ms = behaviour of 0.3.0), merge, export, lean,
        /// sc (self credit), prio (AboveNormal), nogap (no periodic gap), ton (ThinSound), puf0 (use only the 6 vanilla buffers),
        /// low0 (nothing at speed &lt;= 90), mmlow (minimap decoupling at speed &lt;= 90), trg0 (trigger pass always runs),
        /// mm&lt;ms&gt; (minimap interval, MinimapMaxFps off), mf&lt;fps&gt; (MinimapMaxFps), mt&lt;steps&gt; (minimap interval at speed &lt;= 90). Example: "tk03+merge+export+mm50".
        /// </summary>
        public static void SetProfile(string name)
        {
            ApplyConfig();
            foreach (string raw in (name ?? "").Split('+'))
            {
                string t = raw.Trim().ToLowerInvariant();
                if (t.Length == 0 || t == "cfg") continue;
                if (t == "tk03") { Merge.MaxSteps = 1; Export.OnDemand = false; State.Lean = false; Export.MinimapMs = 8; _selfCredit = false; _simPrio = ThreadPriority.Normal; Merge.ThinSound = false; }
                else if (t == "low0") Export.MinimapLow = false;
                else if (t == "mmlow") Export.MinimapLow = true;
                else if (t == "merge") Merge.MaxSteps = Math.Max(2, _cfgMerge);
                else if (t == "export") Export.OnDemand = true;
                else if (t == "lean") State.Lean = true;
                else if (t == "sc") _selfCredit = true;
                else if (t == "prio") _simPrio = ThreadPriority.AboveNormal;
                else if (t == "nogap") _gapEveryMs = 0;
                else if (t == "ton") Merge.ThinSound = true;
                else if (t == "puf0") _noExtra = true;
                else if (t == "spiel") Export.OnlySpectator = false;
                else if (t == "trg0") IdleTriggers.On = false;
                else if (t.StartsWith("mm") && int.TryParse(t.Substring(2), out int ms)) { Export.MinimapMs = ms; Export.MinimapMaxFps = 0; }
                else if (t.StartsWith("mf") && int.TryParse(t.Substring(2), out int mf)) Export.MinimapMaxFps = mf;
                else if (t.StartsWith("mt") && int.TryParse(t.Substring(2), out int mt)) Export.MinimapLowTicks = Math.Max(1, mt);
                else _log.LogWarning(P + "SetProfile: unknown '" + t + "'");
            }
            Export.Force = true;
            _log.LogInfo(P + "Profile '" + name + "': merge=" + Merge.MaxSteps + " onDemand=" + Export.OnDemand + " lean=" + State.Lean + " minimapMs=" + Export.MinimapMs + " minimapMaxFps=" + Export.MinimapMaxFps + " minimapTicksUpTo90=" + Export.MinimapLowTicks +
                         " selfCredit=" + _selfCredit + " prio=" + _simPrio + " gapEveryMs=" + _gapEveryMs + " thinSound=" + Merge.ThinSound + " noExtra=" + _noExtra +
                         " minimapUpTo90=" + Export.MinimapLow + " skipIdleTriggers=" + IdleTriggers.On);
        }

        /// <summary>Units held by the display against the DLL's display list (ghost check), see Export.Consistency.</summary>
        public static string Consistency() => Export.Consistency();

        // EngineInterface.run: route the result array, Deserialize and CopyPlayStateStruct through State.cs.
        private static IEnumerable<CodeInstruction> RunTranspiler(IEnumerable<CodeInstruction> code)
        {
            var list = new List<CodeInstruction>(code);
            int deser = 0, copy = 0, arr = 0;
            foreach (var ci in list)
            {
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is System.Reflection.MethodInfo m && m.DeclaringType == typeof(EngineInterface))
                {
                    if (m.Name == "Deserialize" && m.ReturnType == typeof(EngineInterface.PlayStateReturnData)) deser++;
                    else if (m.Name == "CopyPlayStateStruct") copy++;
                }
                else if (ci.opcode == OpCodes.Newarr && ci.operand is Type t && t == typeof(byte)) arr++;
            }
            if (deser != 1 || copy != 1 || arr != 1)
            {
                _log.LogWarning(P + "run: expected 1 place each, found newarr=" + arr + " deserialize=" + deser + " copy=" + copy + " - LeanState and state comparison off.");
                return list;
            }
            foreach (var ci in list)
            {
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is System.Reflection.MethodInfo m && m.DeclaringType == typeof(EngineInterface))
                {
                    if (m.Name == "Deserialize" && m.ReturnType == typeof(EngineInterface.PlayStateReturnData)) { ci.opcode = OpCodes.Call; ci.operand = AccessTools.Method(typeof(State), nameof(State.Deser)); }
                    else if (m.Name == "CopyPlayStateStruct") { ci.opcode = OpCodes.Call; ci.operand = AccessTools.Method(typeof(State), nameof(State.Copy)); }
                }
                else if (ci.opcode == OpCodes.Newarr && ci.operand is Type t && t == typeof(byte)) { ci.opcode = OpCodes.Call; ci.operand = AccessTools.Method(typeof(State), nameof(State.RetArray)); }
            }
            State.Hooked = true;
            return list;
        }

        private static HarmonyMethod M(string n) => new HarmonyMethod(typeof(SpeedPart), n);

        /// <summary>Hooks allowed: speed &gt; 90, no multiplayer.</summary>
        internal static bool ActiveRate(Director d) => _enabled && d != null && !_mp(d) && 1.0 / _eft(d) > 90.5;

        /// <summary>Single player at speed &lt;= 90: only the parts with an "UpTo90" setting may act here. Never in multiplayer.</summary>
        internal static bool LowRate(Director d) => _enabled && d != null && !_mp(d) && 1.0 / _eft(d) <= 90.5;

        // ---------- a) Credit by the clock ----------
        private static bool TimerPrefix(Director __instance)
        {
            Interlocked.Increment(ref cTimer);
            bool act = ActiveRate(__instance);
            TuneOs(act);
            if (!act || !_credit)
            {
                _wasActive = false;
                if (_running(__instance) && !_paused(__instance))
                {
                    Interlocked.Increment(ref cCredit);
                    if (Export.MinimapLow && LowRate(__instance)) CapBacklogLow(__instance);
                }
                return true; // original: one step per tick
            }
            Credit(__instance);
            // rest of the original unchanged
            double p = _pending(__instance);
            if (p != 0.0)
            {
                // TimeSpan.FromSeconds rounds to whole ms; only below 0.5 ms (speed > 2000) would the period become 0 and the timer fire only
                // once. Up to speed 1500 that does not happen (measured: ~980 ticks/s at speed 1100-1200); the lower limit is a pure precaution.
                if (_minTimerMs > 0 && p < _minTimerMs / 1000.0) { p = _minTimerMs / 1000.0; cTimerClamp++; }
                _timer(__instance).Change(TimeSpan.Zero, TimeSpan.FromSeconds(p));
                _pending(__instance) = 0.0;
            }
            __instance.UpdateMultiplayer(false);
            return false;
        }

        // MinimapDecoupleUpTo90: the game queues a step per timer tick without a limit. In vanilla a slow step hides that; with steps
        // three times as fast, the backlog of a hitch would be caught up in a visible fast-forward. So, as above speed 90, at most
        // BacklogMs of game time stay queued; the rest expires. The original adds one step after this, so one is taken away here.
        private static void CapBacklogLow(Director d)
        {
            int max = Math.Max(4, (int)(_backlogMs / 1000.0 / _eft(d)));
            if (Volatile.Read(ref _frames(d)) < max) return;
            Interlocked.Decrement(ref _frames(d));
            Interlocked.Increment(ref cCapped);
        }

        // Saving: Director.SafeToSave requires FramesToProcess <= 0 and waits for that for at most 1 s (on the main thread).
        // At high speed there is always a backlog; saving would then fail silently. Therefore: discard the backlog (steps that were
        // never computed) and credit nothing until SafeToSave ends. After that the game pauses itself until FinishedSaving.
        private static volatile bool _saveHold;
        private static long cSaveHolds;
        private static void SafeToSavePrefix(Director __instance)
        {
            if (!_enabled || !ActiveRate(__instance)) return;
            _saveHold = true;
            Interlocked.Exchange(ref _frames(__instance), 0);
            Interlocked.Increment(ref cSaveHolds);
        }
        private static Exception SafeToSaveFinalizer(Exception __exception) { _saveHold = false; return __exception; }

        private static void Credit(Director __instance)
        {
            lock (CreditLock)
            {
                if (!_running(__instance) || _paused(__instance) || _saveHold) _wasActive = false;
                else
                {
                    double fps = 1.0 / _eft(__instance);
                    long now = Clock.ElapsedTicks;
                    if (!_wasActive || fps != _lastFps) { _anchor = now; _credited = 0; _lastFps = fps; _wasActive = true; }
                    long due = (long)((now - _anchor) * fps / Stopwatch.Frequency) + 1; // +1: one step at once, as in vanilla
                    long add = due - _credited;
                    _credited = due;
                    if (add > 0)
                    {
                        int max = Math.Max(4, (int)(fps * _backlogMs / 1000.0));
                        int room = max - Volatile.Read(ref _frames(__instance));
                        if (_gate) room = Math.Min(room, FreeCount() - Volatile.Read(ref _frames(__instance)));
                        int give = (int)Math.Min(add, Math.Max(0, room));
                        if (give > 0) Interlocked.Add(ref _frames(__instance), give);
                        cCredit += give; cCapped += add - give;
                    }
                }
            }
        }

        // ---------- b) Buffers ----------
        private static void CtorPostfix(MemoryBuffers __instance) { Reserve(__instance); if (!_lazy) AddBuffers(__instance, "in the constructor"); }

        // Reserve capacity up front: a later Add() does not allocate a new array. Add() raises the count before it writes the entry, so the
        // simulation thread can still see an empty entry for a moment: every reader on that thread skips null (an exception there ends
        // the thread, and the game stands still for good).
        private static void Reserve(MemoryBuffers mb) { var pool = _pool(mb); if (pool.Capacity < VanillaBuffers + 64) pool.Capacity = VanillaBuffers + 64; }

        // f) On the main thread at the start of Director.Update, as soon as speed > 90 applies for the first time.
        private static void LazyAdd()
        {
            var mb = MemoryBuffers.instance;
            if (mb == null || _pool(mb).Count > VanillaBuffers || _extraBuffers <= 0 || !ActiveRate(Director.instance)) return;
            AddBuffers(mb, "at the first speed > 90");
        }

        private static void AddBuffers(MemoryBuffers mb, string wann)
        {
            var pool = _pool(mb);
            if (pool.Count > VanillaBuffers || _extraBuffers <= 0) return;
            int radar = pool[0].radarMap?.Length ?? 0;
            for (int i = 0; i < _extraBuffers; i++)
                pool.Add(new MemoryBuffers.MemBuffer
                {
                    memory = new short[pool[0].memory.Length],
                    radarMap = radar > 0 ? new byte[radar] : null,
                    MPChores = new byte[pool[0].MPChores.Length],
                    bufferID = pool.Count,
                });
            _log.LogInfo(P + _extraBuffers + " extra buffers created (" + wann + "), now " + pool.Count + ".");
        }

        private static void RadarPostfix(MemoryBuffers __instance, int size)
        {
            var pool = _pool(__instance);
            for (int i = VanillaBuffers; i < pool.Count; i++) pool[i].radarMap = new byte[size * size * 4];
        }

        private static void ResetPostfix(MemoryBuffers __instance)
        {
            var pool = _pool(__instance);
            for (int i = VanillaBuffers; i < pool.Count; i++)
            {
                var b = pool[i];
                b.numTiles = 0; b.frameID = 0L; b.locked = false; b.gotData = false; b.beingFilled = false;
            }
            State.Reset(); Export.Force = true;
        }

        private static int Limit(List<MemoryBuffers.MemBuffer> pool) =>
            ActiveRate(Director.instance) && !_noExtra ? pool.Count : Math.Min(VanillaBuffers, pool.Count);

        // Replaces getFreeBuffer (same logic, only with a limit of 6 at vanilla speed).
        private static bool FreePrefix(MemoryBuffers __instance, bool writing, ref MemoryBuffers.MemBuffer __result)
        {
            var pool = _pool(__instance);
            int lim = Limit(pool);
            for (int i = 0; i < lim; i++)
            {
                var item = pool[i];
                if (item == null) continue;
                if (!item.locked && !item.gotData)
                {
                    item.locked = true;
                    if (writing)
                    {
                        item.frameID = _frameId();
                        item.processed = false;
                        item.beingFilled = true;
                        _frameId()++;
                        Interlocked.Increment(ref cExec);
                    }
                    __result = item;
                    return false;
                }
            }
            if (writing) Interlocked.Increment(ref cDrop);
            __result = null;
            return false;
        }

        private static int FreeCount()
        {
            var mb = MemoryBuffers.instance;
            if (mb == null) return int.MaxValue / 2;
            var pool = _pool(mb);
            int lim = Limit(pool), n = 0;
            for (int i = 0; i < lim; i++) { var b = pool[i]; if (b != null && !b.locked && !b.gotData) n++; }
            return n;
        }

        private static bool HasFree()
        {
            var mb = MemoryBuffers.instance;
            if (mb == null) return true;
            var pool = _pool(mb);
            int lim = Limit(pool);
            for (int i = 0; i < lim; i++) { var b = pool[i]; if (b != null && !b.locked && !b.gotData) return true; }
            return false;
        }

        private static void RenderPostfix(MemoryBuffers.MemBuffer __result) { if (__result != null) cRendered++; }

        // Director.Update: "if (num >= 3 || ...) break;" -> replace 3 with PerFrame().
        private static IEnumerable<CodeInstruction> UpdateTranspiler(IEnumerable<CodeInstruction> code)
        {
            var list = new List<CodeInstruction>(code);
            int at = -1, n = 0;
            for (int i = 1; i < list.Count - 1; i++)
                if (list[i].opcode == OpCodes.Ldc_I4_3 && list[i - 1].IsLdloc() && (list[i + 1].opcode == OpCodes.Bge || list[i + 1].opcode == OpCodes.Bge_S)) { at = i; n++; }
            // Only the one comparison "num >= 3"; another 3 that a mod may have added stays untouched.
            if (n == 1) list[at] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(SpeedPart), nameof(PerFrame))).MoveLabelsFrom(list[at]);
            else _log.LogWarning(P + "Update: comparison 'num >= 3' found " + n + " times (expected 1) - at most 3 buffers per frame as in the original.");
            return list;
        }

        public static int PerFrame()
        {
            if (!_drainAll || !ActiveRate(Director.instance)) return 3;
            // g) Time budget: checked after every processed buffer ("num >= PerFrame()"); 0 ends the loop.
            if (_budgetMs > 0 && (Clock.ElapsedTicks - _updStart) * 1000 / Stopwatch.Frequency >= _budgetMs) { cBudgetStops++; return 0; }
            var mb = MemoryBuffers.instance;
            if (_perFrame > 0) return _perFrame;
            return mb == null ? 3 : _pool(mb).Count; // at most the whole pool once per frame, otherwise the frame never ends
        }

        // ---------- c) do not drop ----------
        // Caution: APIShared wraps EngineInterface.run in the lock threadLock. There must be no waiting inside it,
        // otherwise the main thread (needs the same lock) no longer gets a turn and frees no buffers -> standstill.
        // So only give the step back here and wait afterwards: after run() (outside the lock) runSimTickTest calls
        // EditorDirector.updateTick() (only a counter for the display).
        [ThreadStatic] private static bool _needWait;

        private static bool RunPrefix(ref int __result, out long __state)
        {
            __state = Clock.ElapsedTicks;
            // Idle detected: more than 1 ms passed since the end of the last step (the simulation slept).
            if ((__state - _lastRunEnd) * 1000 > Stopwatch.Frequency) _lastIdleTicks = __state;
            bool act = ActiveRate(Director.instance);
            StepActive = act;
            var want = act ? _simPrio : ThreadPriority.Normal;
            if (want != _prioNow) { _prioNow = want; try { Thread.CurrentThread.Priority = want; } catch { } }
            if (!_noDrop || !act || HasFree()) return true;
            // Give the step back: runSimTickTest has already decremented FramesToProcess.
            // While the game waits for a safe moment to save (SaveHold), it expires instead.
            if (!_saveHold)
            Interlocked.Increment(ref _frames(Director.instance));
            Interlocked.Increment(ref cRequeue);
            _needWait = true;
            __state = -1;
            __result = 0;
            return false;
        }

        // h) Gaps for the Unity thread: threadLock is not fair. If the simulation runs without idling,
        // the Unity thread hardly gets the lock any more (frame rate drops, polling by other mods stalls). Here, after run()
        // and therefore OUTSIDE the lock, pause 1 ms if the last Unity frame is too old or the simulation ran for GapEveryMs
        // without idling.
        private static long _lastFrameTicks, _lastIdleTicks, _lastRunEnd;
        private static long cGaps;

        private static void Gap()
        {
            if (_gapEveryMs <= 0 && _minUnityFps <= 0) return;
            if (!ActiveRate(Director.instance)) return;
            long now = Clock.ElapsedTicks, f = Stopwatch.Frequency;
            bool alt = _minUnityFps > 0 && (now - Volatile.Read(ref _lastFrameTicks)) * _minUnityFps > f;
            bool lang = _gapEveryMs > 0 && (now - _lastIdleTicks) * 1000 > _gapEveryMs * f;
            if (!alt && !lang) return;
            Thread.Sleep(1);
            _lastIdleTicks = Clock.ElapsedTicks;
            Interlocked.Increment(ref cGaps);
        }

        // Pauses and waits belong between two steps, outside the engine lock. A hook on EngineInterface.run is too early (APIShared holds the
        // lock around the whole call). EditorDirector.updateTick, which the game calls right after it, is only "currentTicks++": as soon as
        // another mod has the step loop compiled anew, the JIT inlines that call and a hook on it never runs again - then nothing paused at
        // all and the picture stood still at high speed. So the call in the loop itself is replaced by ours.
        private static bool _inLoop;

        private static IEnumerable<CodeInstruction> LoopTranspiler(IEnumerable<CodeInstruction> code)
        {
            var list = new List<CodeInstruction>(code);
            var tick = AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.updateTick));
            int at = list.FindIndex(c => c.Calls(tick));
            _inLoop = at >= 0 && list.FindLastIndex(c => c.Calls(tick)) == at;
            if (_inLoop) { list[at].opcode = OpCodes.Call; list[at].operand = AccessTools.Method(typeof(SpeedPart), nameof(AfterStep)); }
            else _log.LogWarning(P + "step loop: call of updateTick not found once - pauses stay on updateTick itself.");
            return list;
        }

        public static void AfterStep(EditorDirector director)
        {
            BetweenSteps();
            director.updateTick();
        }

        private static void UpdateTickPrefix() { if (!_inLoop) BetweenSteps(); }

        private static void BetweenSteps()
        {
            Gap();
            if (_selfCredit && _credit) { Director d = Director.instance; if (ActiveRate(d)) Credit(d); }
            if (!_needWait) return;
            _needWait = false;
            var sw = Stopwatch.StartNew();
            while (!HasFree() && sw.ElapsedMilliseconds < _waitMs) Thread.Sleep(1);
            Interlocked.Increment(ref cWaited);
        }

        // preDLLCallActions runs in run() right after lock(threadLock): separates waiting for the lock from the computing time.
        private static void PreDllPrefix() { _tLock = Clock.ElapsedTicks; }

        private static void RunPostfix(long __state)
        {
            _lastRunEnd = Clock.ElapsedTicks;
            if (__state < 0) return;
            long end = _lastRunEnd;
            Interlocked.Add(ref cTickTicks, end - __state);
            if (_tLock >= __state) Interlocked.Add(ref cLockTicks, _tLock - __state);
            _tLock = 0;
        }

        // ---------- d) Windows ----------
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint p);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint p);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr h, int cls, ref PowerThrottling info, int size);
        [StructLayout(LayoutKind.Sequential)] private struct PowerThrottling { public uint Version, ControlMask, StateMask; }

        private static void TuneOs(bool act)
        {
            if (act == _osTuned) return;
            lock (CreditLock)
            {
                if (act == _osTuned) return;
                _osTuned = act;
                try
                {
                    if (_timerRes) { if (act) timeBeginPeriod(1); else timeEndPeriod(1); }
                    if (_noThrottle)
                    {
                        // ControlMask: EXECUTION_SPEED (1) | IGNORE_TIMER_RESOLUTION (4); StateMask 0 = do not throttle.
                        // Back: ControlMask 0 = Windows decides by itself again.
                        var s = new PowerThrottling { Version = 1, ControlMask = act ? 5u : 0u, StateMask = 0 };
                        SetProcessInformation(GetCurrentProcess(), 4, ref s, Marshal.SizeOf(typeof(PowerThrottling)));
                    }
                    _log.LogInfo(P + (act ? "Speed > 90: Windows settings applied." : "Speed <= 90: Windows settings restored."));
                }
                catch (Exception e) { _log.LogWarning(P + "Windows settings: " + e.Message); }
            }
        }

        // ---------- e) HUD once per frame ----------
        // Director.Update calls NoesisGUIUpdateChecksInGame (pure HUD display from GameData.lastGameState) after EVERY
        // buffer. With many buffers per frame the last state is enough: skip the calls in the buffer loop and make up for them once
        // right before NoesisGUIUpdateChecksComplete (end of Update).
        private static void UpdatePrefix(out long __state)
        {
            __state = Clock.ElapsedTicks; _updStart = __state; _inUpdate = true;
            if (_lazy && _enabled) LazyAdd();
        }

        private static void StartTimer(out long __state) { __state = Clock.ElapsedTicks; }
        private static void MapPostfix(long __state) { cMapTicks += Clock.ElapsedTicks - __state; }

        private static bool UiPrefix(out long __state)
        {
            __state = Clock.ElapsedTicks;
            if (_uiOnce && _inUpdate && ActiveRate(Director.instance)) { _uiPending = true; cUiSkipped++; __state = -1; return false; }
            return true;
        }

        private static void UiPostfix(long __state)
        {
            if (__state < 0) return;
            cUiTicks += Clock.ElapsedTicks - __state; cUiCalls++;
        }

        private static void UiCompletePrefix(FatControler __instance)
        {
            if (!_uiPending) return;
            _uiPending = false;
            bool was = _inUpdate; _inUpdate = false;
            try { __instance.NoesisGUIUpdateChecksInGame(); } finally { _inUpdate = was; }
        }

        // ---------- Diagnostics ----------
        private static void UpdatePostfix(Director __instance, long __state)
        {
            _inUpdate = false;
            Volatile.Write(ref _lastFrameTicks, Clock.ElapsedTicks);
            cUpdTicks += Clock.ElapsedTicks - __state;
            cFrames++;
            Export.FrameNo++;
            if ((cFrames & 255) == 1) { try { Export.RefreshRate = UnityEngine.Screen.currentResolution.refreshRate; } catch { } }
            if (!_diag) return;
            long now = Clock.ElapsedTicks;
            if (_diagStart == 0) { _diagStart = now; return; }
            double s = (now - _diagStart) / (double)Stopwatch.Frequency;
            if (s < _diagSeconds) return;
            _diagStart = now;
            long t = Interlocked.Exchange(ref cTimer, 0), cr = Interlocked.Exchange(ref cCredit, 0), ca = Interlocked.Exchange(ref cCapped, 0);
            long ex = Interlocked.Exchange(ref cExec, 0), dr = Interlocked.Exchange(ref cDrop, 0), wa = Interlocked.Exchange(ref cWaited, 0);
            long rq = Interlocked.Exchange(ref cRequeue, 0), rd = cRendered, fr = cFrames, tt = Interlocked.Exchange(ref cTickTicks, 0), lk = Interlocked.Exchange(ref cLockTicks, 0);
            long ud = cUpdTicks, mp = cMapTicks, ui = cUiTicks, uc = cUiCalls, us = cUiSkipped;
            cRendered = 0; cFrames = 0; cUpdTicks = cMapTicks = cUiTicks = cUiCalls = cUiSkipped = 0;
            double f = 1000.0 / Stopwatch.Frequency;
            if (!_running(__instance)) return;
            double fps = 1.0 / _eft(__instance);
            _log.LogInfo(P + "DIAG speed=" + fps.ToString("F0") + " active=" + ActiveRate(__instance) +
                         " ticks_s=" + (t / s).ToString("F1") + " credited_s=" + (cr / s).ToString("F1") + " expired_s=" + (ca / s).ToString("F1") +
                         " executed_s=" + (ex / s).ToString("F1") + " dropped_s=" + (dr / s).ToString("F1") + " waited_s=" + (wa / s).ToString("F1") +
                         " returned_s=" + (rq / s).ToString("F1") + " rendered_s=" + (rd / s).ToString("F1") + " frames_s=" + (fr / s).ToString("F1") +
                         " tick_ms=" + (ex > 0 ? tt * 1000.0 / Stopwatch.Frequency / ex : 0).ToString("F2") + " lock_wait_ms=" + (ex > 0 ? lk * 1000.0 / Stopwatch.Frequency / ex : 0).ToString("F2") + " sim_load=" + (tt / (double)Stopwatch.Frequency / s * 100).ToString("F0") + "%" +
                         " backlog=" + _frames(__instance) +
                         " | main: update_ms_s=" + (ud * f / s).ToString("F0") + " map_ms_per_buffer=" + (rd > 0 ? mp * f / rd : 0).ToString("F2") +
                         " hud_ms_per_call=" + (uc > 0 ? ui * f / uc : 0).ToString("F2") + " hud_calls_s=" + (uc / s).ToString("F1") + " hud_saved_s=" + (us / s).ToString("F1") +
                         " gaps_s=" + (Interlocked.Exchange(ref cGaps, 0) / s).ToString("F1") +
                         " budget_stops_s=" + (Interlocked.Exchange(ref cBudgetStops, 0) / s).ToString("F1") + " buffers=" + (MemoryBuffers.instance != null ? _pool(MemoryBuffers.instance).Count : 0) +
                         " minimap=" + Interlocked.Exchange(ref Export.Drawn, 0) + "/" + Interlocked.Exchange(ref Export.SkippedDraw, 0) + " refused=" + Interlocked.Exchange(ref Export.Refused, 0) + " leak=" + BufferGuard.Freed +
                         " | shown_s=" + (Interlocked.Exchange(ref Export.Shown, 0) / s).ToString("F1") + " hidden_s=" + (Interlocked.Exchange(ref Export.Hidden, 0) / s).ToString("F1") +
                         " merge=" + Interlocked.Exchange(ref Merge.Merged, 0) + "/" + Interlocked.Exchange(ref Merge.Standalone, 0) + "/" + Interlocked.Exchange(ref Merge.SealedSteps, 0) +
                         " records=" + Interlocked.Exchange(ref Merge.Records, 0) + " seals=" + Merge.WhyText() + "state_built_s=" + (Interlocked.Exchange(ref State.Built, 0) / s).ToString("F1") +
                         " state_saved_s=" + (Interlocked.Exchange(ref State.Reused, 0) / s).ToString("F1") + " fields=" + State.WhyText() + "sound_dropped=" + Interlocked.Exchange(ref Merge.SoundsDropped, 0) +
                         " timer_clamped=" + Interlocked.Exchange(ref cTimerClamp, 0) + " units=" + Export.Consistency());
        }
    }
}
