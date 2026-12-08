// Simulation tick: write the values per AI lord into the cave tables, log the number of engines per attack.
// Offsets: player block 0x379ADD0 + p·0x583C (character +0x2300, attack state +0x2BA4, engineers (role 10) +0x2BA8,
// previous attacks +0x3924). AIC 0x404C950 + (character−1)·0x5E4 (harrasment_machines +0x1D0, max +0x1F0,
// siege_machines +0x218, siege_eng_amount +0x23C). Units 0x67E8400 + i·0x490.
using System;
using System.Runtime.InteropServices;

namespace xCara.MoreSiegeEnginesDE
{
    internal static unsafe class Control
    {
        private const long PB = 0x379ADD0, AIOBJ = 0x404C950, AILINEUP = 0x8574C44, UNITS = 0x67E8400, BUILDINGS = 0x64CCBB0;
        private const int PS = 0x583C, AIC = 0x5E4, US = 0x490, BS = 0x32C;
        private const int P_CHAR = 0x2300, P_STATE = 0x2BA4, P_ENGINEERS = 0x2BA8, P_ATTACKS = 0x3924;
        private const int U_ALIVE = 0x6E4, U_TYPE = 0x6E6, U_OWNER = 0x6EE, U_TRIBE = 0x930, U_ROLE = 0xA82;
        private static readonly int[] EngineTypes = { 39, 40, 58, 59, 60, 77 };

        private static int _lastTick = int.MinValue, _errors, _logs;
        private static readonly string[] _names = new string[9];
        private static readonly bool[] _resolved = new bool[9];
        private static readonly int[] _nextTry = new int[9], _state = new int[9], _maxEngines = new int[9], _maxEngineers = new int[9], _maxTents = new int[9];

        private static int* Player(byte* b, int p, int off) => (int*)(b + PB + (long)p * PS + off);
        private static int* Aic(byte* b, int ch, int off) => (int*)(b + AIOBJ + (long)(ch - 1) * AIC + off);
        private static short* U(byte* b, int i, int off) => (short*)(b + UNITS + (long)i * US + off);
        private static int UnitCount(byte* b) => Math.Min(*(int*)(b + UNITS), 20000);

        private static void Log(string s) { if (Plugin.LogDetails.Value && _logs++ < 400) Plugin.Log.LogInfo(s); }

        internal static void Tick(long baseAdr, int tick)
        {
            byte* b = (byte*)baseAdr;
            try
            {
                if (tick < _lastTick || _lastTick == int.MinValue) NewGame();
                _lastTick = tick;
                for (int p = 1; p <= 8; p++)
                {
                    if (*(int*)(b + AILINEUP + p * 4) <= 0 || *Player(b, p, P_CHAR) == 0) continue;
                    if (!_resolved[p] || (string.IsNullOrEmpty(_names[p]) && tick >= _nextTry[p])) Resolve(b, p, tick);
                    if (tick % 50 == 0) Count(b, p);
                }
            }
            catch (Exception e) { if (_errors++ < 10) Plugin.Log.LogError("[tick] " + e); }
        }

        private static void NewGame()
        {
            Array.Clear(_resolved, 0, 9); Array.Clear(_state, 0, 9); Array.Clear(_maxEngines, 0, 9); Array.Clear(_maxEngineers, 0, 9); Array.Clear(_maxTents, 0, 9);
            for (int i = 0; i < 9; i++) _names[i] = null;
            if (Plugin.TableRamp != IntPtr.Zero) Marshal.Copy(new byte[0x80], 0, Plugin.TableRamp, 0x80);
            Lords.Load("siege_engines");
            Plugin.Log.LogInfo("[tick] new game.");
        }

        private static void Resolve(byte* b, int p, int tick)
        {
            string name = Lords.AiName(p);
            _nextTry[p] = tick + 200;
            bool changed = !_resolved[p] || _names[p] != name;
            _resolved[p] = true; _names[p] = name;
            bool noRamp = Lords.Number(name, "no_ramp", Plugin.NoRamp.Value ? 1 : 0) != 0;
            int passes = Math.Max(1, Math.Min(8, Lords.Number(name, "passes", Plugin.Passes.Value)));
            if (Plugin.TableRamp != IntPtr.Zero)
            {
                Marshal.WriteInt32(Plugin.TableRamp, 4 * p, noRamp ? 0x7FFF : 0);
                Marshal.WriteInt32(Plugin.TablePasses, 4 * p, passes);
            }
            if (!changed) return;
            int ch = *Player(b, p, P_CHAR);
            var raid = new int[8]; var siege = new int[8];
            for (int i = 0; i < 8; i++) { raid[i] = *Aic(b, ch, 0x1D0 + 4 * i); siege[i] = *Aic(b, ch, 0x218 + 4 * i); }
            Plugin.Log.LogInfo($"[ai] player {p} \"{name}\" (character {ch}{(Lords.HasBlock(name) ? ", lordjson block" : ", cfg")}): ramp {(noRamp ? "off" : "unchanged")}, " +
                $"passes {passes} | siege_machines [{string.Join(",", siege)}], siege_eng_amount {*Aic(b, ch, 0x23C)}, " +
                $"harrasment_machines [{string.Join(",", raid)}] (tents: 190 catapult, 193 ram, 358 fire ballista), max {*Aic(b, ch, 0x1F0)}");
        }

        // engines per attack: maximum during states 3–7, logged at the end
        private static void Count(byte* b, int p)
        {
            int z = *Player(b, p, P_STATE);
            bool running = z >= 3 && z <= 7;
            if (running)
            {
                int n = UnitCount(b), engines = 0;
                for (int i = 1; i < n; i++)
                {
                    if (*U(b, i, U_ALIVE) == 0 || *U(b, i, U_OWNER) != p) continue;
                    int t = *U(b, i, U_TYPE), r = *U(b, i, U_ROLE);
                    // no role and no group = engines on the own castle
                    if ((r != 0 || *U(b, i, U_TRIBE) != 0) && Array.IndexOf(EngineTypes, t) >= 0) engines++;
                }
                if (engines > _maxEngines[p]) _maxEngines[p] = engines;
                int tents = 0, nb = Math.Min(*(int*)(b + BUILDINGS + 0x50), 8000);
                for (int j = 1; j <= nb; j++)
                {
                    byte* bb = b + BUILDINGS + (long)j * BS;
                    int bt = *(short*)(bb + 0x12E);
                    if (*(short*)(bb + 0x12C) != 0 && *(short*)(bb + 0x132) == p && (bt == 54 || (bt >= 80 && bt <= 84))) tents++;
                }
                if (tents > _maxTents[p]) _maxTents[p] = tents;
                int engineers = *Player(b, p, P_ENGINEERS);
                if (engineers > _maxEngineers[p]) _maxEngineers[p] = engineers;
            }
            if (_state[p] < 3 && z >= 3 && z <= 7)
                Log($"[attack] player {p} \"{_names[p]}\" marches (attack no. {*Player(b, p, P_ATTACKS)}, engineers {*Player(b, p, P_ENGINEERS)}, engine build calls so far {(Plugin.Calls != IntPtr.Zero ? Marshal.ReadInt32(Plugin.Calls) : -1)}).");
            if (_state[p] >= 3 && _state[p] <= 9 && z == 0)
            {
                Log($"[attack] player {p} \"{_names[p]}\": attack over – at most {_maxEngines[p]} siege engines and {_maxTents[p]} tents at once, {_maxEngineers[p]} engineers.");
                _maxEngines[p] = 0; _maxEngineers[p] = 0; _maxTents[p] = 0;
            }
            _state[p] = z;
        }
    }
}
