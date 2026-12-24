using APIShared;
using APIShared.Presentation;
using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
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
        internal static ManualLogSource Log;
        private static bool _enabled, _timerRes, _noThrottle, _osTuned;
        private static bool deferHud, pendingHud;
        private static readonly object OsLock = new object();
        private static int _cfgMaxFps, fallbackMs, lastRefresh;
        private static RadarRefreshRegistration radar;
        internal static bool Diag => false;
        [ThreadStatic] internal static bool StepActive;
        internal static bool ActiveRate(Director director) => _enabled && SinglePlayerTickScheduling.IsAccelerated(director);

        internal static void Init(ConfigFile Config, ManualLogSource Logger, Harmony h)
        {
            Log = Logger;
            const string a = "Speed";
            _enabled = Config.Bind(a, "Enabled", true, "Hooks active at speed > 90. false = pure vanilla (diagnostics still count).").Value;
            _timerRes = Config.Bind(a, "TimerResolution1ms", true, "At speed > 90 request a Windows timer resolution of 1 ms (timeBeginPeriod).").Value;
            _noThrottle = Config.Bind(a, "NoPowerThrottling", true, "At speed > 90 switch off power throttling (EcoQoS, timer resolution in the background) for this process.").Value;
            bool uiOnce = Config.Bind(a, "UiOncePerFrame", true, "At speed > 90 run the HUD update (NoesisGUIUpdateChecksInGame) once per frame instead of once per buffer.").Value;
            var _credit = Config.Bind(a, "ClockCredit", true, "Use elapsed time instead of counting timer callbacks at singleplayer speeds above 20.").Value;
            var _drainAll = Config.Bind(a, "DrainAllBuffers", true, "At singleplayer speeds above 20, allow more than three finished pictures per frame.").Value;
            var _noDrop = Config.Bind(a, "NoDrop", true, "No buffer free -> wait instead of dropping the step.").Value;
            var _perFrame = Config.Bind(a, "MaxBuffersPerFrame", 0, new ConfigDescription("Process at most this many buffers per frame (0 = the whole pool).", new AcceptableValueRange<int>(0, 64))).Value;
            var _backlogMs = Config.Bind(a, "BacklogMs", 100, new ConfigDescription("Largest backlog in ms of game time (at the current speed); the excess expires.", new AcceptableValueRange<int>(10, 2000))).Value;
            var _gapEveryMs = Config.Bind(a, "GapEveryMs", 35, new ConfigDescription("At speed > 90: if the simulation runs this many ms without idling, pause 1 ms outside the engine lock (0 = off).", new AcceptableValueRange<int>(0, 1000))).Value;
            bool minimap = Config.Bind(a, "MinimapDecouple", true, "Ask APIShared to limit accelerated minimap draws and wait for pending uploads when compatible with the other requests.").Value;
            int minimapMs = Config.Bind(a, "MinimapEveryMs", 50, new ConfigDescription("Used only with MinimapMaxFps = 0: draw the minimap at most every this many real ms above speed 90 (0 = every step).", new AcceptableValueRange<int>(0, 1000))).Value;
            _cfgMaxFps = Config.Bind(a, "MinimapMaxFps", 60, new ConfigDescription("Above speed 90 draw the minimap at most this many times per second, and never more often than the screen's refresh rate (0 = use MinimapEveryMs). The default 60 yields to active refresh requests from other mods. At speed 1200 a unit at full speed moves one minimap pixel every 14 ms.", new AcceptableValueRange<int>(0, 240))).Value;
            var _cfgLowTicks = Config.Bind(a, "MinimapEveryTicksUpTo90", 16, new ConfigDescription("With MinimapDecoupleUpTo90: draw the minimap every this many steps at speed 90 and below (16 = one pixel of a knight at full speed; 1 = every step). A camera move draws at once.", new AcceptableValueRange<int>(1, 200))).Value;
            int mergeSteps = Config.Bind(a, "MergeSteps", 128, new ConfigDescription("Merge the display records of up to this many steps into one buffer for the main thread (1 = off).", new AcceptableValueRange<int>(1, 1024))).Value;
            bool onDemand = Config.Bind(a, "ExportOnDemand", true, "Full display export (map section, object lists) only for shown steps, one per Unity frame (native patch, checks the original bytes, otherwise off).").Value;
            int maxHiddenMs = Config.Bind(a, "MaxHiddenMs", 50, new ConfigDescription("A full export again after this many real ms at the latest, even without a new frame.", new AcceptableValueRange<int>(5, 1000))).Value;
            bool onlySpec = Config.Bind(a, "ExportOnDemandOnlySpectator", true, "ExportOnDemand only in spectator mode. In a played game every step then stays exported, because the data under the mouse pointer comes from the export.").Value;
            bool lean = Config.Bind(a, "LeanState", true, "Build the game state (PlayState, > 100 KB per step) only for shown steps and when a watched field changed; otherwise a shallow copy of the last one.").Value;
            var _cfgMinimapLow = Config.Bind(a, "MinimapDecoupleUpTo90", true, "MinimapDecouple also at speed 90 and below (single player only): the minimap is drawn every MinimapEveryTicksUpTo90 steps instead of on every step. Saves 5-7 ms per step on an 800 map with a zoomed-out minimap.").Value;
            bool thin = Config.Bind(a, "ThinSound", false, "Leave out sounds (record type 16) of steps that are not shown. Off = every sound arrives.").Value;
            bool _cfgTriggers = Config.Bind(a, "SkipIdleTriggerScan", true, "Skip empty Script Extender trigger passes.").Value;
            if (!SinglePlayerTickScheduling.TryRegister(Guid, out var clock, out string reason))
            {
                Log.LogWarning(P + "Shared speed unavailable: " + reason);
                return;
            }
            clock.SetContinuousYield(true);
            clock.SetNormalSpeedPacing(true);
            clock.Configure(_enabled, _backlogMs, _drainAll, _perFrame, _credit, _noDrop, _gapEveryMs);
            if (!_enabled) return;
            Log.LogInfo(P + "APIShared scheduling registered.");
            fallbackMs = minimapMs;
            Export.MaxHiddenMs = maxHiddenMs;
            Export.OnlySpectator = onlySpec;
            Merge.MaxSteps = mergeSteps;
            Merge.ThinSound = thin;
            State.Lean = lean;
            State.Init();
            h.Patch(AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.run)),
                prefix: M(nameof(BeginStep)), transpiler: M(nameof(RunTranspiler)));
            Export.Install(h);
            if (mergeSteps > 1)
            {
                if (State.Hooked && State.Ready)
                {
                    Merge.Install(h);
                    Log.LogInfo(P + "Six-buffer merge installed. Maximum steps per picture: " + mergeSteps);
                }
                else Log.LogWarning(P + "Step merging unavailable without state tracking.");
            }
            if (_cfgTriggers) IdleTriggers.Install(h);
            if (uiOnce)
            {
                h.Patch(AccessTools.Method(typeof(Director), "Update"),
                    prefix: M(nameof(BeginHud)), finalizer: M(nameof(EndHud)));
                h.Patch(AccessTools.Method(typeof(FatControler), nameof(FatControler.NoesisGUIUpdateChecksComplete)),
                    prefix: M(nameof(FlushHud)));
                h.Patch(AccessTools.Method(typeof(FatControler), nameof(FatControler.NoesisGUIUpdateChecksInGame)),
                    prefix: M(nameof(DeferHud)));
            }
            UnityEngine.Application.onBeforeRender += OnRender;
            if (minimap || _cfgMinimapLow || onDemand)
                ApiShared.ForMod(Guid).WhenReady(client =>
                {
                    if (client.State != NativeApiState.Ready)
                    {
                        Log.LogWarning(P + "Native presentation services unavailable.");
                        return;
                    }
                    if (onDemand) Export.Start();
                    if (!minimap && !_cfgMinimapLow) return;
                    if (!RadarPresentation.TryRegister(Guid, "speed-radar", out radar, out string error, acceleratedOnly: true))
                    {
                        Log.LogWarning(P + error);
                        return;
                    }
                    if (_cfgMinimapLow) radar.SetNormalTickInterval(_cfgLowTicks);
                    Log.LogInfo(P + "Shared radar registered.");
                    if (minimap)
                    {
                        radar.SetUploadPacing(true);
                        refreshEnabled = true;
                    }
                    // Sample the layout actually uploaded, not the next picture queued by the worker.
                    h.Patch(AccessTools.Method(typeof(FatControler), "RadarScrollMap"),
                        prefix: M(nameof(CheckRadarPress)));
                    radar.SetProjectionObservation(true);
                    trackRadar = true;
                });
        }

        private static volatile bool refreshEnabled;

        private static void OnRender()
        {
            TuneOs(ActiveRate(Director.instance));
            if (refreshEnabled) UpdateRefreshRate();
            if (trackRadar) RememberPresentedRadar();
        }

        private static bool trackRadar;
        private static GameMap presentedMap;
        private static long presentedSequence;
        private static int presentedWidth;
        private static global::Enums.Dircs presentedRotation;

        private static void RememberPresentedRadar()
        {
            var map = GameMap.instance;
            if (map == null || !ReferenceEquals(map, presentedMap))
            {
                presentedMap = map;
                presentedSequence = 0;
            }
            if (map == null || map.pendingRotationtriggered ||
                !RadarPresentation.TryGetDisplayedProjection(out var sample) ||
                sample.Sequence == presentedSequence) return;
            presentedWidth = sample.Width;
            presentedRotation = map.CurrentRotation();
            presentedSequence = sample.Sequence;
        }

        // Rotation and resizing replace the engine's click lookup before the texture
        // reaches the screen. A press on that old texture cannot safely start a drag.
        private static bool CheckRadarPress(FatControler __instance, ref bool ___radarScrollTrigged)
        {
            if (!trackRadar || !__instance.mouseIsDown || !FatControler.MouseIsDownStroke) return true;
            var map = GameMap.instance;
            var director = Director.instance;
            if (map == null || director == null || director.MultiplayerGame || !director.SimRunning ||
                !ReferenceEquals(map, presentedMap) || presentedSequence == 0) return true;
            if (!map.pendingRotationtriggered && map.RadarMapWidth == presentedWidth &&
                map.CurrentRotation() == presentedRotation) return true;
            ___radarScrollTrigged = false;
            return false;
        }

        // Restrict coalescing to the normal accelerated Update. A failed pass must
        // never suppress the next frame, a late reader or an ordinary HUD call.
        private static void BeginHud() => deferHud = ActiveRate(Director.instance);
        private static bool DeferHud()
        {
            if (!deferHud) return true;
            pendingHud = true;
            return false;
        }
        private static void FlushHud(FatControler __instance)
        {
            deferHud = false;
            if (!pendingHud) return;
            pendingHud = false;
            __instance.NoesisGUIUpdateChecksInGame();
        }
        private static void EndHud() => pendingHud = deferHud = false;

        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint p);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint p);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr h, int cls, ref PowerThrottling info, int size);
        [StructLayout(LayoutKind.Sequential)] private struct PowerThrottling { public uint Version, ControlMask, StateMask; }

        private static void TuneOs(bool act)
        {
            if (act == _osTuned) return;
            lock (OsLock)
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
                    Log.LogInfo(P + (act ? "Speed > 90: Windows settings applied." : "Speed <= 90: Windows settings restored."));
                }
                catch (Exception e) { Log.LogWarning(P + "Windows settings: " + e.Message); }
            }
        }

        private static void UpdateRefreshRate()
        {
            int hz = UnityEngine.Screen.currentResolution.refreshRate;
            if (hz <= 0) hz = 60;
            if (hz == lastRefresh) return;
            lastRefresh = hz;
            int ms = _cfgMaxFps == 0 ? fallbackMs : (int)Math.Ceiling(1000.0 / Math.Min(hz, _cfgMaxFps));
            // An unmodified display default must not defeat an active minimap throttle.
            if (_cfgMaxFps == 60) radar.SetFallbackInterval(ms);
            else radar.SetInterval(ms);
        }

        private static void BeginStep() => StepActive = ActiveRate(Director.instance);
        public static string Consistency() => Export.Consistency();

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
                Log.LogWarning(P + "run: expected 1 place each, found newarr=" + arr + " deserialize=" + deser + " copy=" + copy + " - LeanState and state comparison off.");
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
    }
}
