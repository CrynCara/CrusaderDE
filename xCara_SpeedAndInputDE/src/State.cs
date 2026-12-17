// PlayState on demand ("lean state", 0.4.0).
//
// EngineInterface.run does three things with the result block of every step:
//   new byte[size]                         a fresh result array (~2.8 KB)
//   Deserialize<PlayStateReturnData>       AllocHGlobal + Marshal.PtrToStructure
//   CopyPlayStateStruct                    a new PlayState object: two int[10000] and ~60 smaller arrays, more than 100 KB
// At 1200 steps per second that is more than 100 MB of garbage per second for states of which only the newest one per frame is used.
//
// A transpiler routes the three places through this class (the hooks of other mods on EngineInterface.run and
// the call itself stay as they are). At speed > 90 in single player:
//   - the result array comes from a ring of four reused, zeroed arrays (the DLL does not write every field);
//   - the raw result is compared with the step before in a list of watched fields (app mode, selection, messages, insults, camera
//     target, file names, pause, chat ...) and checked for one-step flags (rotation, flatten, selection box, frame skip, forced app
//     mode, camera target). "Changed" makes Merge keep the step as a buffer of its own, so its state reaches setGameState;
//   - with LeanState on, a hidden step (Export.StepShown == false) without such a change does not build a PlayState: its buffer gets
//     a shallow copy of the last state that was built. HUD numbers are then at most one shown step (one frame) old.
// The watched list is the union of the lists of several earlier experiments. A field that is not on it and pulses for a single hidden step
// would be missed - that risk exists for merged steps in general (only the newest state of a merged buffer is used) and is why
// LeanState has its own switch.
// Outside the active rate everything is exactly the game's own code path (fresh array, Deserialize, CopyPlayStateStruct).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using PSR = EngineInterface.PlayStateReturnData;

namespace xCara.SpeedAndInputDE
{
    internal static unsafe class State
    {
        internal static bool Ready => _ready;
        internal static bool Lean;       // switch (may change while the game runs)
        internal static bool Hooked;     // the transpiler found all three places
        internal static bool Changed;    // simulation thread: watched field differs from the step before, or a one-step flag is set
        internal static long Built, Reused;

        private static int[] _watch;     // (offset, length) pairs
        private static int[] _pulse;     // (offset, length) pairs: any non-zero byte counts
        private static int _offCamX = -1, _offCamY = -1;
        private static byte[] _prev;
        private static bool _havePrev, _build = true, _ready;
        private static EngineInterface.PlayState _pristine;
        private static Func<object, object> _clone;
        private static readonly byte[][] Ring = new byte[4][];
        private static int _ring;
        internal static readonly Dictionary<string, long> WhyField = new Dictionary<string, long>();
        private static string[] _watchName;

        private static readonly string[] Watched =
        {
            "numSelectedChimps", "app_mode", "app_sub_mode", "in_structure", "in_structure_type", "in_chimp", "in_chimp_type",
            "playerdesc_message", "playerdesc_message2", "marry_status", "marry_text", "mill_message", "force_app_mode", "chimp_comments",
            "camera_target_x", "camera_target_y", "camera_target_z", "camera_target_flat", "inbuilding_help_id", "SkipFrame",
            "panel_text_group", "panel_text_text", "free_buildingCheat", "editor_time_paused", "game_paused", "numMPChatEntries", "chat_store_data",
            "mpkick", "messageFrom", "skirmish_needs_help", "skirmish_player_requesting_type", "skirmish_player_requesting_amount",
            "skirmish_order", "skirmish_order_player", "skirmish_order_from_player", "lord_alive", "extremeEnabled", "mouse_selector_state",
            "skirmishInsultFrom", "skirmishInsult", "resyncPercent", "messageFromcharacter", "game_type", "spectatorMode",
            "speechFileName", "musicFileName", "binkFileName", "teams", "mp_stats_valid",
            "rotateHappened", "flattenedHappened", "completeSelectionBox",
        };
        private static readonly string[] Pulses = { "rotateHappened", "flattenedHappened", "completeSelectionBox", "SkipFrame", "force_app_mode" };

        internal static void Init()
        {
            try
            {
                Type t = typeof(PSR);
                int size = Marshal.SizeOf(t);
                var offs = new List<int>();
                foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)) offs.Add((int)Marshal.OffsetOf(t, f.Name));
                offs.Add(size); offs.Sort();
                _watch = Ranges(t, Watched, offs, size, out _watchName);
                _pulse = Ranges(t, Pulses, offs, size, out _);
                _prev = new byte[size];
                _offCamX = (int)Marshal.OffsetOf(t, "camera_target_x"); _offCamY = (int)Marshal.OffsetOf(t, "camera_target_y");
                var mc = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
                _clone = (Func<object, object>)Delegate.CreateDelegate(typeof(Func<object, object>), mc);
                _ready = true;
            }
            catch (Exception e) { SpeedPart.Log.LogError("State.Init: " + e.Message + " - lean state off."); _ready = false; }
        }

        private static int[] Ranges(Type t, string[] names, List<int> offs, int size, out string[] found)
        {
            var list = new List<int>(); var fn = new List<string>();
            foreach (string n in names)
            {
                if (t.GetField(n) == null) { SpeedPart.Log.LogWarning("State: field '" + n + "' not found in PlayStateReturnData (ignored)."); continue; }
                int o = (int)Marshal.OffsetOf(t, n);
                int next = size; foreach (int x in offs) if (x > o) { next = x; break; }
                list.Add(o); list.Add(next - o); fn.Add(n);
            }
            found = fn.ToArray();
            return list.ToArray();
        }

        internal static void Reset() { _havePrev = false; _pristine = null; Changed = false; }

        // Replaces "new byte[size]" in run.
        public static byte[] RetArray(int size)
        {
            if (!_ready || !SpeedPart.StepActive) return new byte[size];
            int i = _ring = (_ring + 1) & 3;
            var a = Ring[i];
            if (a == null || a.Length != size) return Ring[i] = new byte[size];
            Array.Clear(a, 0, size);
            return a;
        }

        // Replaces Deserialize<PlayStateReturnData>(array) in run.
        public static PSR Deser(byte[] array)
        {
            Changed = false;
            if (!_ready || !SpeedPart.StepActive || array.Length != _prev.Length)
            {
                _havePrev = false; _pristine = null; _build = true;
                return EngineInterface.Deserialize<PSR>(array);
            }
            bool changed = false, pulse = false;
            fixed (byte* b = array, pv = _prev)
            {
                var p = _pulse;
                for (int i = 0; i < p.Length && !pulse; i += 2)
                    for (int k = 0; k < p[i + 1]; k++) if (b[p[i] + k] != 0) { pulse = true; if (SpeedPart.Diag) Count("pulse" + (i >> 1)); break; }
                // camera jump: both target coordinates positive (GameData.SetCameraFromGameState)
                if (*(short*)(b + _offCamX) > 0 && *(short*)(b + _offCamY) > 0) { pulse = true; if (SpeedPart.Diag) Count("camera"); }
                var w = _watch;
                for (int i = 0; i < w.Length; i += 2)
                {
                    int o = w[i], len = w[i + 1]; bool diff = false;
                    for (int k = 0; k < len; k++)
                        if (b[o + k] != pv[o + k]) { diff = true; pv[o + k] = b[o + k]; }
                    if (diff) { changed = true; if (_havePrev && SpeedPart.Diag) Count(_watchName[i >> 1]); }
                }
            }
            if (!_havePrev) changed = true;
            _havePrev = true;
            Changed = changed || pulse;
            _build = !Lean || Export.StepShown || Changed || _pristine == null;
            if (_build) { Built++; return EngineInterface.Deserialize<PSR>(array); }
            Reused++;
            return default(PSR);
        }

        // Replaces CopyPlayStateStruct(source, selectedChimps) in run.
        public static EngineInterface.PlayState Copy(PSR source, int[] selectedChimps)
        {
            if (!_ready || !SpeedPart.StepActive) return EngineInterface.CopyPlayStateStruct(source, selectedChimps);
            if (_build)
            {
                var s = EngineInterface.CopyPlayStateStruct(source, selectedChimps);
                // Keep an untouched copy: the game changes a few fields of the object it is handed (setGameState).
                _pristine = Lean ? (EngineInterface.PlayState)_clone(s) : null;
                return s;
            }
            return (EngineInterface.PlayState)_clone(_pristine);
        }

        private static void Count(string n) { lock (WhyField) { WhyField.TryGetValue(n, out long v); WhyField[n] = v + 1; } }

        internal static string WhyText()
        {
            var sb = new System.Text.StringBuilder();
            lock (WhyField) { foreach (var kv in WhyField) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' '); WhyField.Clear(); }
            return sb.ToString();
        }
    }
}
