// Shield assignment and movement, runs on the simulation thread.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace xCara.ShieldEscortDE
{
    internal static unsafe class Escort
    {
        internal const long F_MOVE = 0x196280, F_LEAVE = 0x123EA0, F_DEFENDER = 0x291F0, F_JOIN = 0x11D370;
        private const long PB = 0x379ADD0, AIOBJ = 0x404C950, AILINEUP = 0x8574C44, UNITS = 0x67E8400, BUILDINGS = 0x64CCBB0, GROUPS = 0x7CC6720;
        private const int PS = 0x583C, US = 0x490, BS = 0x32C;
        private const int P_CHAR = 0x2300, P_STATE = 0x2BA4, P_TARGET = 0x2BD4, P_RAIDTARGET = 0x2BD8, P_KEEP = 0x1FC;
        private const int U_ALIVE = 0x6E4, U_TYPE = 0x6E6, U_OWNER = 0x6EE, U_X = 0x71C, U_Y = 0x71E, U_TRIBE = 0x930, U_ROLE = 0xA82;
        private const int B_X = 0x14A, B_Y = 0x14C, B_SIZE = 0x154;
        private const int TYPE_SHIELD = 60;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MoveFn(IntPtr units, int unit, int x, int y, int zero5);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LeaveFn(IntPtr groups, int unit, int group);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void UnitFn(IntPtr ai, int unit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void JoinFn(IntPtr groups, int unit, int group);
        private static MoveFn _move; private static LeaveFn _leave; private static UnitFn _defender; private static JoinFn _join;

        private static int _lastTick = int.MinValue, _errors, _logs;
        private static readonly string[] _names = new string[9];
        private static readonly bool[] _resolved = new bool[9], _enabled = new bool[9];
        private static readonly int[] _lead = new int[9], _state = new int[9], _orders = new int[9], _maxShields = new int[9];
        private sealed class Assignment { public int Group, X, Y, Tick; public bool Removed; }
        private static readonly Dictionary<int, Assignment> _shields = new Dictionary<int, Assignment>();   // unit → assignment
        private static HashSet<int> _ranged = new HashSet<int>();
        private static string _rangedText;
        private static int _accepted, _rejected;

        private static int* Player(byte* b, int p, int off) => (int*)(b + PB + (long)p * PS + off);
        private static short* U(byte* b, int i, int off) => (short*)(b + UNITS + (long)i * US + off);
        private static void Log(string s) { if (Plugin.LogDetails.Value && _logs++ < 400) Plugin.Log.LogInfo(s); }

        internal static void Tick(long baseAdr, int tick)
        {
            byte* b = (byte*)baseAdr;
            try
            {
                if (tick < _lastTick || _lastTick == int.MinValue) NewGame();
                _lastTick = tick;
                if (tick % 20 != 0) return;
                if (_move == null)
                {
                    _move = (MoveFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((long)b + F_MOVE), typeof(MoveFn));
                    _leave = (LeaveFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((long)b + F_LEAVE), typeof(LeaveFn));
                    _defender = (UnitFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((long)b + F_DEFENDER), typeof(UnitFn));
                    _join = (JoinFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((long)b + F_JOIN), typeof(JoinFn));
                }
                if (_rangedText != Plugin.RangedTypes.Value)
                {
                    _rangedText = Plugin.RangedTypes.Value;
                    _ranged = new HashSet<int>();
                    foreach (string t in (_rangedText ?? "").Split(',')) if (int.TryParse(t.Trim(), out int v)) _ranged.Add(v);
                }
                for (int p = 1; p <= 8; p++)
                {
                    if (*(int*)(b + AILINEUP + p * 4) <= 0 || *Player(b, p, P_CHAR) == 0) continue;
                    if (!_resolved[p]) Resolve(p);
                    int z = *Player(b, p, P_STATE);
                    if (_enabled[p] && z >= 4 && z <= 7) Guide(b, p, tick);
                    else if (_enabled[p] && _state[p] >= 4 && _state[p] <= 7) End(b, p, z);
                    _state[p] = z;
                }
            }
            catch (Exception e) { if (_errors++ < 10) Plugin.Log.LogError("[tick] " + e); }
        }

        private static void NewGame()
        {
            Array.Clear(_resolved, 0, 9); Array.Clear(_state, 0, 9); Array.Clear(_orders, 0, 9); Array.Clear(_maxShields, 0, 9);
            _shields.Clear();
            Lords.Load("shield_escort");
            Plugin.Log.LogInfo("[tick] new game.");
        }

        private static void Resolve(int p)
        {
            string name = Lords.AiName(p);
            if (string.IsNullOrEmpty(name)) return;   // name not known yet → next tick
            _resolved[p] = true; _names[p] = name;
            _enabled[p] = Lords.Number(name, "enabled", Plugin.Enabled.Value ? 1 : 0) != 0;
            _lead[p] = Math.Max(0, Math.Min(15, Lords.Number(name, "lead", Plugin.LeadTiles.Value)));
            Plugin.Log.LogInfo($"[ai] player {p} \"{name}\": shield escort {(_enabled[p] ? $"on, lead {_lead[p]}" : "off")} ({(Lords.HasBlock(name) ? "lordjson" : "cfg")}).");
        }

        private sealed class Squad { public int Group, N; public long Sx, Sy; public int X => (int)(Sx / N); public int Y => (int)(Sy / N); public int Shields; }

        private static void Guide(byte* b, int p, int tick)
        {
            int n = Math.Min(*(int*)(b + UNITS), 20000);
            var squads = new Dictionary<int, Squad>();
            var shields = new List<int>();
            for (int i = 1; i < n; i++)
            {
                if (*U(b, i, U_ALIVE) == 0 || *U(b, i, U_OWNER) != p) continue;
                int t = *U(b, i, U_TYPE), r = *U(b, i, U_ROLE);
                // engines from a tent have role 0 but belong to a group
                if (t == TYPE_SHIELD) { if ((r >= 10 && r <= 20) || *U(b, i, U_TRIBE) != 0 || _shields.ContainsKey(i)) shields.Add(i); continue; }
                if (r < 10 || r > 20 || !_ranged.Contains(t)) continue;
                int g = *U(b, i, U_TRIBE);
                if (!squads.TryGetValue(g, out var sq)) squads[g] = sq = new Squad { Group = g };
                sq.N++; sq.Sx += *(ushort*)U(b, i, U_X); sq.Sy += *(ushort*)U(b, i, U_Y);
            }
            if (shields.Count > _maxShields[p]) _maxShields[p] = shields.Count;
            var list = new List<Squad>();
            foreach (var sq in squads.Values) if (sq.N >= 3 && sq.Group > 0) list.Add(sq);
            if (list.Count == 0 || shields.Count == 0) return;
            list.Sort((a, c) => c.N.CompareTo(a.N));
            if (!EnemyKeep(b, p, out int kx, out int ky)) return;

            // keep existing assignments while the group is still there; spread the rest evenly over the groups
            foreach (int s in shields)
                if (_shields.TryGetValue(s, out var so) && squads.TryGetValue(so.Group, out var sq) && sq.N >= 3) sq.Shields++;
            foreach (int s in shields)
            {
                if (_shields.TryGetValue(s, out var so) && squads.TryGetValue(so.Group, out var sq0) && sq0.N >= 3) continue;
                Squad best = list[0];
                foreach (var sq in list) if (sq.Shields * best.N < best.Shields * sq.N) best = sq;   // fewest shields per ranged unit
                best.Shields++;
                if (so == null) _shields[s] = so = new Assignment();
                so.Group = best.Group; so.Tick = -1000;
                if (Plugin.RemoveFromGroup.Value && !so.Removed)
                {
                    int old = *U(b, s, U_TRIBE);
                    if (old != 0) _leave(new IntPtr((long)b + GROUPS), s, old);
                    so.Removed = true;
                }
                Log($"[shield] player {p}: shield {s} escorts group {best.Group} ({best.N} ranged).");
            }

            // join the group of the ranged troops (leave 0x123EA0, join 0x11D370)
            string mode = (Plugin.Mode.Value ?? "Group").Trim().ToLowerInvariant();
            if (mode != "move")
                foreach (int s in shields)
                {
                    var so = _shields[s];
                    int old = *U(b, s, U_TRIBE);
                    if (old == so.Group || so.Group <= 0) continue;
                    IntPtr groups = new IntPtr((long)b + GROUPS);
                    if (old != 0) _leave(groups, s, old);
                    _join(groups, s, so.Group);
                    _orders[p]++;
                    if (_orders[p] <= 20 || _orders[p] % 50 == 0)
                        Log($"[shield] player {p}: shield {s} ({*(ushort*)U(b, s, U_X)}/{*(ushort*)U(b, s, U_Y)}) from group {old} to group {so.Group} ({squads[so.Group].N} ranged at {squads[so.Group].X}/{squads[so.Group].Y}) → now group {*U(b, s, U_TRIBE)}.");
                }
            if (mode == "group") return;

            // target points: group centre + lead towards the keep, several shields side by side
            var row = new Dictionary<int, int>();
            foreach (int s in shields)
            {
                var so = _shields[s];
                var sq = squads[so.Group];
                double dx = kx - sq.X, dy = ky - sq.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1) len = 1;
                double ux = dx / len, uy = dy / len;
                row.TryGetValue(so.Group, out int k); row[so.Group] = k + 1;
                int side = (k + 1) / 2 * 2 * (k % 2 == 0 ? 1 : -1);   // 0, -2, +2, -4, +4 …
                // If the target tile is not walkable or the game rejects it (wall, moat), try step by step closer to the
                // ranged troops, at last 1 tile behind them. Movement uses the game's move order 0x196280.
                int ex = *(ushort*)U(b, s, U_X), ey = *(ushort*)U(b, s, U_Y);
                int tol = Math.Max(1, Plugin.Tolerance.Value);
                int sx0 = (int)Math.Round(sq.X + ux * _lead[p] - uy * side), sy0 = (int)Math.Round(sq.Y + uy * _lead[p] + ux * side);
                bool far = Math.Abs(ex - sx0) > tol + 1 || Math.Abs(ey - sy0) > tol + 1;
                bool newPoint = Math.Abs(so.X - sx0) > tol || Math.Abs(so.Y - sy0) > tol;
                if (!far || (!newPoint && tick - so.Tick < 200)) continue;
                int sx = sx0, sy = sy0, ok = 0, tries = 0;
                for (int v = _lead[p]; v >= -1 && ok == 0; v--)
                {
                    sx = (int)Math.Round(sq.X + ux * v - uy * side); sy = (int)Math.Round(sq.Y + uy * v + ux * side);
                    if (!Walkable(b, sx, sy)) continue;
                    ok = _move(new IntPtr((long)b + UNITS), s, sx, sy, 0);
                    tries++;
                }
                if (ok != 0) _accepted++; else _rejected++;
                so.X = (int)Math.Round(sq.X + ux * _lead[p] - uy * side); so.Y = (int)Math.Round(sq.Y + uy * _lead[p] + ux * side); so.Tick = tick;
                _orders[p]++;
                if (_orders[p] <= 15 || _orders[p] % 50 == 0)
                    Log($"[shield] player {p}: shield {s} ({ex}/{ey}, group {*U(b, s, U_TRIBE)}, role {*U(b, s, U_ROLE)}) → {sx}/{sy} in front of {sq.N} ranged at {sq.X}/{sq.Y}{(ok == 0 ? $" – rejected by the game ({tries} tiles tried)" : "")} (order {_orders[p]}).");
            }
        }

        private static void End(byte* b, int p, int z)
        {
            int returned = 0;
            var gone = new List<int>();
            foreach (var kv in _shields)
            {
                int s = kv.Key;
                if (*U(b, s, U_OWNER) != p) continue;
                gone.Add(s);
                if (kv.Value.Removed && *U(b, s, U_ALIVE) != 0 && *U(b, s, U_TYPE) == TYPE_SHIELD && *U(b, s, U_TRIBE) == 0)
                { _defender(new IntPtr((long)b + AIOBJ), s); returned++; }
            }
            foreach (int s in gone) _shields.Remove(s);
            Log($"[shield] player {p} \"{_names[p]}\": attack over (state {z}) – {_orders[p]} shield orders/group changes, at most {_maxShields[p]} shields (moves accepted {_accepted}, rejected {_rejected}){(returned > 0 ? $", {returned} back to castle defence" : "")}.");
            _orders[p] = 0; _maxShields[p] = 0;
        }

        // the game's walkability map (800 × 800 bytes), the same check 0x196280 does first
        private const long MAP = 0x3A11EA4;
        private static bool Walkable(byte* b, int x, int y) => x >= 0 && y >= 0 && x < 800 && y < 800 && *(b + MAP + (long)y * 800 + x) != 0;

        // keep of the attack target (player +0x2BD4, else raid target +0x2BD8): building +0x1FC
        private static bool EnemyKeep(byte* b, int p, out int x, out int y)
        {
            x = y = 0;
            foreach (int off in new[] { P_TARGET, P_RAIDTARGET })
            {
                int g = *Player(b, p, off);
                if (g < 1 || g > 8 || g == p) continue;
                int building = *Player(b, g, P_KEEP);
                if (building <= 0) continue;
                byte* bb = b + BUILDINGS + (long)building * BS;
                int size = Math.Max(1, Math.Min(*(int*)(bb + B_SIZE), 20));
                x = *(ushort*)(bb + B_X) + size / 2; y = *(ushort*)(bb + B_Y) + size / 2;
                return x > 0 || y > 0;
            }
            return false;
        }
    }
}
