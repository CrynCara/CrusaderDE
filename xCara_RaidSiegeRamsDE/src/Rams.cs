// Raid rams (simulation tick).
// Vanilla (0x2ECD0): a raid places a tent from harrasment_machines (0x6D580, tent 190/193/358). Catapult (39) and fire ballista
// (77) get role 21 and the raid target (+0xA8A) and shoot on their own. A ram (59) never gets an order and stays at the tent.
// (Raid Tent Spawning Fix makes the AI place the tents at all and gives rams from its tents role 21 + raid target.)
//
// Led like normal raid troops (unit logic 0x1520D0, order 9):
//   Distance map 0x5759230 + player·0x4E520·2 (short per tile, index = tile index +0x72C of the unit) measures the walking
//   distance to the player's buildings – only along walkable connections. Value > 15: 0x0EF330(0x60AD660, steps, x, y, enemy)
//   searches with growing radius (5, 10, 20, 30, 60, 120) for the reachable tile with the lowest value ("downhill"), 0x196280
//   moves the ram there. Value ≤ 15: at the target – attack on the nearest enemy building nearby, exactly as the group order 9
//   does it for rams (0x1200A8): 0x0DECE0(0x60AD660, ram, building, &hitTile) returns a tile next to the building, 0x196280
//   drives there, then order +0x918 = 0x65, target +0x934/+0x936, hit tile +0xA00 (+0xA40/+0xA42 as x/y). The group order itself
//   only works for rams with +0xA0C = 4, which raid rams never have – hence done per unit.
//   So rams, like the troops, only attack buildings they can reach.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace xCara.RaidSiegeRamsDE
{
    internal static unsafe class Rams
    {
        private const long PB = 0x379ADD0, AILINEUP = 0x8574C44, UNITS = 0x67E8400;
        private const long BUILDINGS = 0x64CCBB0, DISTMAP = 0x5759230, SEARCH = 0x60AD660, ROW = 0x402FF2C, TILE_Y = 0x3AAE2A4;
        private const long F_PATH = 0x0EF330, F_MOVE = 0x196280, F_AT_BUILDING = 0x0DECE0;
        private const int PS = 0x583C, US = 0x490, BS = 0x32C, TILES = 0x4E520;
        private const int P_CHAR = 0x2300, P_RAID_TARGET = 0x2BD8, P_ATTACK_TARGET = 0x2BD4, P_LIST = 0x35BC, P_LIST_N = 0x3684;
        private const int B_STATE = 0x12C, B_TYPE = 0x12E, B_ID = 0x134, B_X = 0x14A, B_Y = 0x14C, B_SIZE = 0x154, B_LOCK = 0x31A;
        private const int U_ALIVE = 0x6E4, U_TYPE = 0x6E6, U_OWNER = 0x6EE, U_X = 0x71C, U_Y = 0x71E, U_TILE = 0x72C, U_ROLE = 0xA82, U_RAID_TARGET = 0xA8A;
        private const int TYPE_RAM = 59, ROLE_RAID = 21, AT_TARGET = 15, NEAR = 20;
        private static readonly int[] Radii = { 5, 10, 20, 30, 60, 120 };

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PathFn(IntPtr search, int steps, int x, int y, int player);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MoveFn(IntPtr units, int unit, int x, int y, int zero);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AtBuildingFn(IntPtr search, int unit, int building, int* hitTile);
        private static PathFn _path; private static MoveFn _move; private static AtBuildingFn _atBuilding;

        private sealed class Ram { public int Unit, Player, Enemy, Target, TargetId, Steps, Stuck, LastValue = -1; public bool Attacking; }
        private static readonly List<Ram> _rams = new List<Ram>();
        private static int _lastTick = int.MinValue, _errors, _logs;
        private static readonly string[] _names = new string[9];
        private static readonly bool[] _resolved = new bool[9], _on = new bool[9];

        private static void Log(string s) { if (Plugin.LogDetails.Value && _logs++ < 400) Plugin.Log.LogInfo(s); }
        private static short* U(byte* b, int i, int off) => (short*)(b + UNITS + (long)i * US + off);
        private static int* Pl(byte* b, int p, int off) => (int*)(b + PB + (long)p * PS + off);
        private static byte* Bld(byte* b, int n) => b + BUILDINGS + (long)n * BS;
        private static int X(byte* b, int e) => *(ushort*)U(b, e, U_X);
        private static int Y(byte* b, int e) => *(ushort*)U(b, e, U_Y);

        internal static void Tick(long baseAdr, int tick)
        {
            byte* b = (byte*)baseAdr;
            try
            {
                if (tick < _lastTick || _lastTick == int.MinValue) NewGame();
                _lastTick = tick;
                if (tick % 20 != 0) return;
                if (_path == null)
                {
                    _path = (PathFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((long)b + F_PATH), typeof(PathFn));
                    _move = (MoveFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((long)b + F_MOVE), typeof(MoveFn));
                    _atBuilding = (AtBuildingFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((long)b + F_AT_BUILDING), typeof(AtBuildingFn));
                }
                for (int p = 1; p <= 8; p++)
                    if (!_resolved[p] && *(int*)(b + AILINEUP + p * 4) > 0 && *Pl(b, p, P_CHAR) != 0) Resolve(p);
                Lead(b, tick);
                int n = Math.Min(*(int*)(b + UNITS), 20000);
                for (int i = 1; i < n; i++)
                {
                    if (*U(b, i, U_TYPE) != TYPE_RAM || *U(b, i, U_ALIVE) == 0 || *U(b, i, U_ROLE) != ROLE_RAID) continue;
                    int p = *U(b, i, U_OWNER);
                    if (p < 1 || p > 8 || *(int*)(b + AILINEUP + p * 4) <= 0 || !_on[p]) continue;
                    if (_rams.Exists(r => r.Unit == i)) continue;
                    int enemy = Enemy(b, p, i);
                    if (enemy == 0) continue;
                    _rams.Add(new Ram { Unit = i, Player = p, Enemy = enemy });
                    Log($"[raidrams] player {p}: raid ram {i} at {X(b, i)}/{Y(b, i)} taken over – enemy {enemy}, distance value {Value(b, i, enemy)}.");
                }
            }
            catch (Exception e) { if (_errors++ < 10) Plugin.Log.LogError("[raidrams] " + e); }
        }

        private static void NewGame()
        {
            _rams.Clear();
            Array.Clear(_resolved, 0, 9);
            for (int i = 0; i < 9; i++) _names[i] = null;
            Lords.Load("raid_rams");
            Plugin.Log.LogInfo("[raidrams] new game.");
        }

        private static void Resolve(int p)
        {
            string name = Lords.AiName(p);
            _resolved[p] = true; _names[p] = name;
            _on[p] = Lords.Number(name, "enabled", Plugin.Enabled.Value ? 1 : 0) != 0;
            Plugin.Log.LogInfo($"[ai] player {p} \"{name}\" ({(Lords.HasBlock(name) ? "lordjson block" : "cfg")}): raid rams {(_on[p] ? "on" : "off")}.");
        }

        private static int Enemy(byte* b, int p, int e)
        {
            int g = *U(b, e, U_RAID_TARGET);
            if (g < 1 || g > 8) g = *Pl(b, p, P_RAID_TARGET);
            if (g < 1 || g > 8) g = *Pl(b, p, P_ATTACK_TARGET);
            return g >= 1 && g <= 8 && g != p ? g : 0;
        }

        // the enemy's distance map at the unit's tile
        private static int Value(byte* b, int e, int enemy)
        {
            int idx = *(int*)((byte*)U(b, e, U_TILE));
            if (idx < 0 || idx >= TILES) return -1;
            return *(short*)(b + DISTMAP + 2 * ((long)enemy * TILES + idx));
        }

        private static void Lead(byte* b, int tick)
        {
            for (int i = _rams.Count - 1; i >= 0; i--)
            {
                var r = _rams[i];
                int e = r.Unit;
                bool alive = *U(b, e, U_ALIVE) != 0 && *U(b, e, U_TYPE) == TYPE_RAM && *U(b, e, U_OWNER) == r.Player;
                if (!alive) { _rams.RemoveAt(i); Log($"[raidrams] player {r.Player}: ram {e} destroyed ({r.Steps} steps, {(r.Attacking ? "at the target" : "on the way")})."); continue; }

                int value = Value(b, e, r.Enemy);
                if (value > AT_TARGET || value <= 0)
                {
                    // on the way: walk downhill on the distance map like raid troops
                    r.Attacking = false;
                    if (tick % 60 != 0 && r.LastValue == value) continue;   // still moving: replan only every 60 ticks
                    if (Walk(b, r, value)) { r.Steps++; r.Stuck = 0; }
                    else if (++r.Stuck == 5)
                    {
                        // no better reachable tile: attack the nearest building directly
                        Log($"[raidrams] player {r.Player}: ram {e} finds no path to player {r.Enemy} (distance value {value}) – attacking the nearest building.");
                        Attack(b, r, long.MaxValue);
                    }
                    r.LastValue = value;
                    continue;
                }

                // at the target: attack buildings nearby, after destruction the next; check the order every 60 ticks
                byte* z = Bld(b, r.Target);
                bool targetAlive = r.Target > 0 && *(int*)(z + B_ID) == r.TargetId && *(short*)(z + B_STATE) != 0;
                bool attacking = *U(b, e, 0x918) == 0x65 && *(int*)((byte*)U(b, e, 0xA00)) != 0;
                if (r.Attacking && targetAlive && (attacking || tick % 60 != 0)) continue;
                Attack(b, r, NEAR * NEAR);
            }
        }

        // 0x0EF330 with growing radius as at 0x1528C9; accept as soon as the distance value drops by more than 2 (search +0x9C)
        private static bool Walk(byte* b, Ram r, int value)
        {
            int e = r.Unit, x = X(b, e), y = Y(b, e);
            IntPtr search = new IntPtr((long)b + SEARCH);
            int idx = 0;
            foreach (int rad in Radii)
            {
                int t = _path(search, rad, x, y, r.Enemy);
                if (t > 0 && t < TILES) idx = t;
                if (idx > 0 && *(int*)(b + SEARCH + 0x9C) > 2) break;
            }
            if (idx <= 0) return false;
            int zy = *(short*)(b + TILE_Y + 2L * idx);
            if (zy < 0 || zy >= 800) return false;
            int zx = idx - *(int*)(b + ROW + (long)zy * 12);
            if (zx < 0 || zx >= 800 || (zx == x && zy == y)) return false;
            int ok = _move(new IntPtr((long)b + UNITS), e, zx, zy, 0);
            if (r.Steps < 3 || r.Steps % 10 == 0)
                Log($"[raidrams] player {r.Player}: ram {e} {x}/{y} (distance value {value}) → {zx}/{zy}{(ok == 0 ? " – rejected" : "")}.");
            return ok != 0;
        }

        private static void Attack(byte* b, Ram r, long maxDistance2)
        {
            int e = r.Unit;
            int target = Nearest(b, r.Enemy, X(b, e), Y(b, e), maxDistance2);
            if (target <= 0) return;
            int hit = 0;
            int tile = _atBuilding(new IntPtr((long)b + SEARCH), e, target, &hit);
            if (tile <= 0 || tile >= TILES || hit <= 0 || hit >= TILES)
            {
                if (r.Target != target) Log($"[raidrams] player {r.Player}: ram {e} cannot get at building {target}.");
                r.Target = target; r.TargetId = *(int*)(Bld(b, target) + B_ID);
                return;
            }
            int fy = *(short*)(b + TILE_Y + 2L * tile), fx = tile - *(int*)(b + ROW + (long)fy * 12);
            int hy = *(short*)(b + TILE_Y + 2L * hit), hx = hit - *(int*)(b + ROW + (long)hy * 12);
            if (_move(new IntPtr((long)b + UNITS), e, fx, fy, 0) == 0) return;
            // as at 0x12013D: target, order 0x65, hit tile
            *U(b, e, 0x9F4) = 0;
            *U(b, e, 0x934) = (short)fx; *U(b, e, 0x936) = (short)fy;
            *U(b, e, 0x918) = 0x65;
            *U(b, e, 0x99E) = 0;
            *(int*)((byte*)U(b, e, 0xA00)) = hit;
            *U(b, e, 0xA40) = (short)hx; *U(b, e, 0xA42) = (short)hy;
            bool newTarget = target != r.Target;
            r.Target = target; r.TargetId = *(int*)(Bld(b, target) + B_ID);
            if (!r.Attacking || newTarget)
                Log($"[raidrams] player {r.Player}: ram {e} at {X(b, e)}/{Y(b, e)} attacks building {target} (type {*(short*)(Bld(b, target) + B_TYPE)}, player {r.Enemy}) – drives to {fx}/{fy}, hit tile {hx}/{hy}.");
            r.Attacking = true;
        }

        // nearest building from the enemy's building list (the same list raid troops use), at most maxDistance2 away
        private static int Nearest(byte* b, int enemy, int x, int y, long maxDistance2)
        {
            byte* gs = b + PB + (long)enemy * PS;
            int length = Math.Min(*(int*)(gs + P_LIST_N), 300), best = 0;
            long d1 = maxDistance2;
            for (int j = 0; j < length; j++)
            {
                int n = *(short*)(gs + P_LIST + 2 * j);
                if (n <= 0) continue;
                byte* bb = Bld(b, n);
                if (*(short*)(bb + B_STATE) == 0 || *(short*)(bb + B_LOCK) != 0) continue;
                int size = Math.Max(1, Math.Min(*(int*)(bb + B_SIZE), 20));
                long dx = *(ushort*)(bb + B_X) + size / 2 - x, dy = *(ushort*)(bb + B_Y) + size / 2 - y, d = dx * dx + dy * dy;
                if (d < d1) { d1 = d; best = n; }
            }
            return best;
        }
    }
}
