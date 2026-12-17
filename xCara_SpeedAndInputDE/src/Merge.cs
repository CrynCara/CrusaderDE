// Step merging (0.4.0).
//
// Finding: every simulation step fills one MemBuffer with a list of 21-short display records (tile updates, add/update/delete of
// units, objects, animations, on-screen texts, sounds ...). The main thread empties the buffers once per frame, so the step rate is
// capped at "number of buffers x frame rate" (16 x ~55 = ~850-900 steps/s with 0.3.0), and every buffer has a fixed cost on the
// main thread (camera, row manager, GameData.setGameState).
//
// The records are commands that GameMap.processTestMap executes in order. Executing the records of step n and then those of step
// n+1 in ONE call gives the same display as two calls, as long as the per-buffer parts are handled:
//   - GameData.scenario.reset() runs once per call and the scenario records (type 12) are a full list per step
//     -> scenario records of earlier steps in the merged buffer are turned into no-ops, only the newest step's list remains;
//   - the mouse cursor record (type 5) is per step -> same treatment;
//   - PlayState (HUD numbers, camera) is taken from the newest step;
//   - steps whose records or state need their own PlayState or their own call are never merged ("sealed"): speech/music/video
//     (file name comes from that step's state), game over / end timer, UI state, tutorial, auto-placement, rotation, flatten,
//     selection box, forced app mode, camera target, frame skip, negative record count - and (new in 0.4.0, State.cs) every step in
//     which one of the watched PlayState fields differs from the step before.
// No record is dropped: deletes, one-off sounds and messages all reach processTestMap, in their original order.
// (Optional ThinSound: sound-effect records of hidden steps are turned into no-ops - off by default.)
//
// Mechanics: when the simulation thread returns a freshly filled buffer B (MemoryBuffers.returnBuffer) and the previous buffer C is
// still waiting for the main thread, B's records are appended to C and B is handed back as free. getNextBufferToRender and the merge
// share one lock, so the main thread never takes a buffer that is being appended to.
// Only at speed > 90 in single player (SpeedPart.ActiveRate).
using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    internal static class Merge
    {
        private const int Rec = 21;
        private const short Nop = 99;              // record type that processTestMap ignores
        private static readonly object L = new object();
        internal static int MaxSteps;              // 1 = off (may change while the game runs)
        internal static bool ThinSound;
        private static int _maxRecords;
        private static MemoryBuffers.MemBuffer _open;   // newest buffer handed to the main thread and not yet taken
        private static bool _openSealed;
        private static int _openSteps;
        private static readonly List<int> PerStep = new List<int>(64); // record indices in _open that are per-step (types 12, 5)
        private static readonly List<int> Scratch = new List<int>(64);
        private static int _lastAppMode = -1, _lastSubMode = -1;
        internal static long Merged, Standalone, SealedSteps, Records, SoundsDropped;
        // seal reasons: 0 rotate, 1 flatten, 2 selection box, 3 frame skip, 4 forced app mode, 5 camera target, 6 app mode change,
        // 7 game over/end timer/auto lose, 8 speech, 9 music, 10 video, 11 watched state field changed, 12 ui state(22)/tutorial(23),
        // 13 auto placement
        internal static readonly long[] Why = new long[16];
        internal static string WhyText() { var sb = new System.Text.StringBuilder(); for (int i = 0; i < Why.Length; i++) { if (Why[i] != 0) sb.Append(i).Append(':').Append(Why[i]).Append(' '); Why[i] = 0; } return sb.ToString(); }

        internal static void Install(Harmony h)
        {
            _maxRecords = 14700000 / Rec - 4096;
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.returnBuffer)), prefix: new HarmonyMethod(typeof(Merge), nameof(ReturnPrefix)) { priority = Priority.Last });
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.getNextBufferToRender)),
                prefix: new HarmonyMethod(typeof(Merge), nameof(NextPrefix)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(Merge), nameof(NextFinalizer)) { priority = Priority.Last });
            h.Patch(AccessTools.Method(typeof(MemoryBuffers), nameof(MemoryBuffers.resetBuffers)), postfix: new HarmonyMethod(typeof(Merge), nameof(ResetPostfix)));
        }

        private static void NextPrefix(out bool __state) { __state = false; Monitor.Enter(L, ref __state); }

        private static Exception NextFinalizer(bool __state, MemoryBuffers.MemBuffer __result, Exception __exception)
        {
            if (__result != null && ReferenceEquals(__result, _open)) _open = null;
            if (__state) Monitor.Exit(L);
            return __exception;
        }

        private static void ResetPostfix() { lock (L) { _open = null; _lastAppMode = _lastSubMode = -1; } }

        // Simulation thread: end of EngineInterface.run. (The main thread also calls returnBuffer, then beingFilled is false.)
        private static bool ReturnPrefix(MemoryBuffers.MemBuffer buf)
        {
            if (buf == null || !buf.beingFilled) return true;
            if (MaxSteps <= 1 || !SpeedPart.ActiveRate(Director.instance))
            {
                if (_open != null) lock (L) { _open = null; }
                return true;
            }
            int n = buf.numTiles;
            if (n > _maxRecords || buf.memory == null) { lock (L) { _open = null; } return true; }
            bool special = n < 0 || Special(buf, n);
            lock (L)
            {
                var c = _open;
                if (c != null && !special && !_openSealed && _openSteps < MaxSteps && c.gotData && !c.locked && !c.processed
                    && c.numTiles >= 0 && c.numTiles + n <= _maxRecords && c.memory != null
                    && APIShared.Presentation.RadarPresentation.TryMergeRadar(c, buf))
                {
                    // older per-step records lose their effect, the new step brings its own
                    short[] cm = c.memory;
                    for (int i = 0; i < PerStep.Count; i++) cm[PerStep[i] * Rec] = Nop;
                    PerStep.Clear();
                    int baseIdx = c.numTiles;
                    if (n > 0) Buffer.BlockCopy(buf.memory, 0, cm, baseIdx * Rec * 2, n * Rec * 2);
                    for (int i = 0; i < Scratch.Count; i++) PerStep.Add(baseIdx + Scratch[i]);
                    c.numTiles = baseIdx + n;
                    c.gameState = buf.gameState;
                    _openSteps++;
                    // hand B back as free (never shown on its own)
                    buf.numTiles = 0;
                    buf.beingFilled = false;
                    buf.gotData = false;
                    buf.locked = false;
                    Merged++; Records += n;
                    return false;
                }
                // B becomes the next buffer for the main thread
                _open = buf; _openSealed = special; _openSteps = 1;
                PerStep.Clear();
                if (!special) PerStep.AddRange(Scratch);
                Standalone++; if (special) SealedSteps++;
                Records += Math.Max(0, n);
            }
            return true;
        }

        // Fills Scratch with the per-step record indices of this buffer; true = must stay a buffer of its own.
        private static bool Special(MemoryBuffers.MemBuffer b, int n)
        {
            Scratch.Clear();
            var s = b.gameState;
            if (s == null) return true;
            int why = 0;
            if (s.rotateHappened != 0) why |= 1;
            if (s.flattenedHappened != 0) why |= 2;
            if (s.completeSelectionBox != 0) why |= 4;
            if (s.SkipFrame != 0) why |= 8;
            if (s.force_app_mode != 0) why |= 16;
            if (s.camera_target_x > 0 && s.camera_target_y > 0) why |= 32;
            if (s.app_mode != _lastAppMode || s.app_sub_mode != _lastSubMode) why |= 64;
            bool special = why != 0;
            for (int k = 0; k < 7; k++) if ((why & (1 << k)) != 0) Why[k]++;
            if (State.Changed) { special = true; Why[11]++; }
            _lastAppMode = s.app_mode; _lastSubMode = s.app_sub_mode;
            bool thin = ThinSound && !Export.StepShown;
            short[] m = b.memory;
            for (int i = 0, o = 0; i < n; i++, o += Rec)
            {
                switch (m[o])
                {
                    case 5: Scratch.Add(i); break;
                    case 12: if (m[o + 5] < 0 || m[o + 3] > 0) { special = true; Why[7]++; } else Scratch.Add(i); break;
                    case 16: if (thin) { m[o] = Nop; SoundsDropped++; } break;
                    // music volume/stop (19 with mode > 1) and video stop (21 with a negative id) do not read the step's PlayState
                    case 19: if (m[o + 12] <= 1) { special = true; Why[9]++; } break;
                    case 21: if (m[o + 3] >= 0) { special = true; Why[10]++; } break;
                    case 18: case 22: case 23: case 25: special = true; Why[m[o] == 18 ? 8 : m[o] == 25 ? 13 : 12]++; break;
                }
            }
            return special;
        }
    }
}
