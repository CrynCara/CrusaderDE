// Spot search for raid tents (simulation tick). Replaces the reference region of the original search 0x58BE0 with the most
// common walkable region around the keep and checks the 3×3 tiles of the tent itself.
// Offsets: player block 0x379ADD0 + p·0x583C (keep building +0x1FC, gold +0x50C, character +0x2300, raid target +0x2BD8);
// AIC 0x404C950 + (character−1)·0x5E4 (harrasment_machines +0x1D0, max_harrasment_machines +0x1F0);
// buildings 0x64CCBB0 + n·0x32C (tile +0x14A/+0x14C); units 0x67E8400 + i·0x490.
// Map: on-map 0x3A11EA4 (y·800+x, byte); row start 0x402FF2C (int, stride 12) → index = row(y)+x for:
//   tile flags 0x48F71B0 (dword; 0x100 wall, 0x400 building), map 0x4ACE010 (short), building no. 0x4B6AA50 (short),
//   unit list head 0x4C559B0 (short), region 0x50EC690 (short).
// Cell grid 0x34A9F70, cell (cx·160+cy)·0x30: +0x5B834/37/38/3E/3F/40/43 must be 0 (as in 0x58BE0).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace xCara.RaidTentSpawningFixDE
{
    internal static unsafe class SpotSearch
    {
        private const long PB = 0x379ADD0, AIOBJ = 0x404C950, AILINEUP = 0x8574C44, UNITS = 0x67E8400, BUILD = 0x64CCBB0;
        private const long ONMAP = 0x3A11EA4, ROW = 0x402FF2C, FLAGS = 0x48F71B0, MAP2 = 0x4ACE010, BLD = 0x4B6AA50, UNITHEAD = 0x4C559B0, REGION = 0x50EC690, GRID = 0x34A9F70;
        private const int PS = 0x583C, AIC = 0x5E4, US = 0x490, BS = 0x32C;
        private const uint FLAG_MASK = 0x1 | 0x4 | 0x30 | 0x100 | 0x400 | 0x3000 | 0x100000 | 0x200000 | 0xF000000 | 0x10000000 | 0x20000000 | 0x40000000;

        private static int _lastTick = int.MinValue, _errors, _logs;
        private static readonly string[] _names = new string[9];
        private static readonly bool[] _resolved = new bool[9], _on = new bool[9], _reported = new bool[9];
        private static readonly int[] _radius = new int[9], _distance = new int[9], _attempts = new int[9], _placed = new int[9], _rejected = new int[9], _noSpot = new int[9];
        private static readonly Dictionary<int, int>[] _blocked = new Dictionary<int, int>[9];   // cell (cx|cy<<16) → blocked until tick
        private static readonly List<(int Player, int X, int Y, int Until)> _tents = new List<(int, int, int, int)>();   // placed raid tents
        private static readonly HashSet<int> _marked = new HashSet<int>();

        private static void Log(string s) { if (Plugin.LogDetails.Value && _logs++ < 500) Plugin.Log.LogInfo(s); }
        private static int* Pl(byte* b, int p, int off) => (int*)(b + PB + (long)p * PS + off);
        private static int Row(byte* b, int y) => *(int*)(b + ROW + (long)y * 12);

        internal static void Tick(long baseAdr, int tick)
        {
            byte* b = (byte*)baseAdr;
            try
            {
                if (tick < _lastTick || _lastTick == int.MinValue) NewGame();
                _lastTick = tick;
                if (tick % 10 != 0) return;
                if (tick % 20 == 0 && Plugin.MarkRams.Value && _tents.Count > 0) MarkRams(b, tick);
                for (int p = 1; p <= 8; p++)
                {
                    if (*(int*)(b + AILINEUP + p * 4) <= 0 || *Pl(b, p, 0x2300) == 0) continue;
                    if (!_resolved[p]) Resolve(b, p);
                    if (!_on[p]) continue;
                    Result(b, p, tick);
                    if (Marshal.ReadInt32(Plugin.TabCell, 4 * p) == 0 && *Pl(b, p, 0x50C) >= 450 && tick % 50 == 0)
                        Search(b, p, tick);
                }
            }
            catch (Exception e) { if (_errors++ < 10) Plugin.Log.LogError("[raidtents] " + e); }
        }

        private static void NewGame()
        {
            Array.Clear(_resolved, 0, 9); Array.Clear(_reported, 0, 9); Array.Clear(_placed, 0, 9); Array.Clear(_rejected, 0, 9); Array.Clear(_noSpot, 0, 9);
            for (int i = 0; i < 9; i++) { _names[i] = null; _blocked[i] = new Dictionary<int, int>(); _attempts[i] = 0; }
            _tents.Clear(); _marked.Clear();
            if (Plugin.TabCell != IntPtr.Zero) Marshal.Copy(new byte[0x140], 0, Plugin.TabCell, 0x140);
            Lords.Load("raid_tents");
            Plugin.Log.LogInfo("[raidtents] new game.");
        }

        private static void Resolve(byte* b, int p)
        {
            string name = Lords.AiName(p);
            _resolved[p] = true; _names[p] = name;
            _on[p] = Lords.Number(name, "enabled", Plugin.Enabled.Value ? 1 : 0) != 0;
            _radius[p] = Math.Max(2, Math.Min(40, Lords.Number(name, "radius", Plugin.Radius.Value)));
            _distance[p] = Math.Max(0, Math.Min(40, Lords.Number(name, "enemy_distance", Plugin.EnemyDistance.Value)));
            int ch = *Pl(b, p, 0x2300);
            var list = new int[8];
            for (int i = 0; i < 8; i++) list[i] = *(int*)(b + AIOBJ + (long)(ch - 1) * AIC + 0x1D0 + 4 * i);
            int max = *(int*)(b + AIOBJ + (long)(ch - 1) * AIC + 0x1F0);
            string hint = max <= 0 ? " – max_harrasment_machines is 0: no raid engines"
                : list[0] == 0 ? " – first entry of harrasment_machines is 0: the game never tries raid engines"
                : Array.Exists(list, v => v != 0 && v != 190 && v != 191 && v != 192 && v != 193 && v != 194 && v != 358) ? " – note: values other than 190/193/358 (tents) give no raid engine"
                : "";
            Plugin.Log.LogInfo($"[ai] player {p} \"{name}\" (character {ch}{(Lords.HasBlock(name) ? ", lordjson block" : ", cfg")}): raid tent search {(_on[p] ? "on" : "off")}, " +
                $"radius {_radius[p]} cells, enemy distance {_distance[p]} | harrasment_machines [{string.Join(",", list)}], max {max}{hint}");
        }

        // evaluate the last placement (cave B)
        private static void Result(byte* b, int p, int tick)
        {
            int v = Marshal.ReadInt32(Plugin.TabAttempts, 4 * p);
            if (v == _attempts[p]) return;
            _attempts[p] = v;
            int cell = Marshal.ReadInt32(Plugin.TabUsed, 4 * p);
            if (cell == 0) return;   // the original search had supplied the spot
            int flag = Marshal.ReadInt32(Plugin.TabFlag, 4 * p);
            _blocked[p][cell] = tick + Plugin.BlockTicks.Value;
            int x = (cell & 0xFFFF) * 5, y = (cell >> 16) * 5;
            if (flag == 0) { _placed[p]++; _tents.Add((p, x + 1, y + 1, tick + 20000)); Log($"[raidtents] player {p} \"{_names[p]}\": tent placed at {x}/{y} (total {_placed[p]})."); }
            else { _rejected[p]++; Log($"[raidtents] player {p} \"{_names[p]}\": tent at {x}/{y} rejected (flag {flag}, reason 0x{*(int*)(b + 0x60AD4B4):X}) – next spot."); }
        }

        private static void Search(byte* b, int p, int tick)
        {
            int ch = *Pl(b, p, 0x2300);
            if (*(int*)(b + AIOBJ + (long)(ch - 1) * AIC + 0x1F0) <= 0 || *(int*)(b + AIOBJ + (long)(ch - 1) * AIC + 0x1D0) == 0) return;
            int kb = *Pl(b, p, 0x1FC);
            if (kb <= 0) return;
            byte* keep = b + BUILD + (long)kb * BS;
            int kx = *(short*)(keep + 0x14A), ky = *(short*)(keep + 0x14C);
            if (kx <= 0 || ky <= 0) return;

            int region = MainRegion(b, kx, ky);
            if (region == 0) { if (_noSpot[p]++ < 3) Log($"[raidtents] player {p}: no walkable region around the keep {kx}/{ky}."); return; }

            // foreign units nearby
            var foreign = new List<(int X, int Y)>();
            int n = Math.Min(*(int*)(b + UNITS), 20000);
            int dist = _distance[p];
            int reach = _radius[p] * 5 + 10 + dist;
            if (dist > 0)
                for (int i = 1; i < n; i++)
                {
                    byte* u = b + UNITS + (long)i * US;
                    if (*(short*)(u + 0x6E4) == 0) continue;
                    int o = *(short*)(u + 0x6EE);
                    if (o == 0 || o == p) continue;
                    int ux = *(short*)(u + 0x71C), uy = *(short*)(u + 0x71E);
                    if (Math.Abs(ux - kx) <= reach && Math.Abs(uy - ky) <= reach) foreign.Add((ux, uy));
                }

            int kcx = kx / 5, kcy = ky / 5, r = _radius[p];
            Outside(b, kx, ky, r * 5 + 15);
            int bestCell = 0, bestD = int.MaxValue;
            int[] reasons = new int[9];
            var blocked = _blocked[p];
            for (int cx = kcx - r; cx <= kcx + r; cx++)
                for (int cy = kcy - r; cy <= kcy + r; cy++)
                {
                    if (cx < 1 || cy < 1 || cx >= 159 || cy >= 159) continue;
                    int dx = cx * 5 + 1 - kx, dy = cy * 5 + 1 - ky, d = dx * dx + dy * dy;
                    if (d >= bestD || d > r * r * 25) continue;
                    int key = cx | (cy << 16);
                    if (blocked.TryGetValue(key, out int until) && until > tick) { reasons[0]++; continue; }
                    int reason = Check(b, cx, cy, region);
                    if (reason == 0 && !IsOutside(cx * 5 + 1, cy * 5 + 1)) reason = 8;
                    if (reason == 0 && dist > 0)
                        foreach (var f in foreign)
                        {
                            int fx = f.X - (cx * 5 + 1), fy = f.Y - (cy * 5 + 1);
                            if (fx * fx + fy * fy < dist * dist) { reason = 7; break; }
                        }
                    if (reason != 0) { reasons[reason]++; continue; }
                    bestCell = key; bestD = d;
                }
            if (bestCell != 0)
            {
                Marshal.WriteInt32(Plugin.TabCell, 4 * p, bestCell);
                if (!_reported[p]) { _reported[p] = true; Log($"[raidtents] player {p} \"{_names[p]}\": first tent spot {(bestCell & 0xFFFF) * 5}/{(bestCell >> 16) * 5}, keep {kx}/{ky}, region {region}."); }
            }
            else if (_noSpot[p]++ < 5)
                Log($"[raidtents] player {p} \"{_names[p]}\": no tent spot within radius {r} (blocked {reasons[0]}, cell occupied {reasons[1]}, off map {reasons[2]}, " +
                    $"region {reasons[3]}, tile flags {reasons[4]}, building/object {reasons[5]}, unit {reasons[6]}, enemy near {reasons[7]}, inside the castle {reasons[8]}).");
        }

        // 0 = free; otherwise reason 1..6
        private static int Check(byte* b, int cx, int cy, int region)
        {
            byte* z = b + GRID + ((long)cx * 160 + cy) * 0x30;
            if (z[0x5B834] != 0 || z[0x5B837] != 0 || (sbyte)z[0x5B838] > 0 || z[0x5B83E] != 0 || z[0x5B83F] != 0 || z[0x5B840] != 0 || z[0x5B843] != 0) return 1;
            for (int j = 0; j < 3; j++)
                for (int i = 0; i < 3; i++)
                {
                    int x = cx * 5 + i, y = cy * 5 + j;
                    if (x < 0 || y < 0 || x >= 800 || y >= 800 || b[ONMAP + (long)y * 800 + x] == 0) return 2;
                    long idx = Row(b, y) + x;
                    if (*(short*)(b + REGION + idx * 2) != region) return 3;
                    if ((*(uint*)(b + FLAGS + idx * 4) & FLAG_MASK) != 0) return 4;
                    if (*(short*)(b + MAP2 + idx * 2) != 0 || *(short*)(b + BLD + idx * 2) != 0) return 5;
                    if (*(short*)(b + UNITHEAD + idx * 2) != 0) return 6;
                }
            return 0;
        }

        // Rams (type 59) leave the raid tent with role 0, catapults/fire ballistas with role 21 (raid). A new ram of the player
        // at the spot of a placed raid tent gets role 21 and the raid target (+0xA8A), so controllers such as Raid Siege Rams
        // recognise it as a raid engine. The game itself gives raid rams no target.
        private static void MarkRams(byte* b, int tick)
        {
            _tents.RemoveAll(z => z.Until < tick);
            int n = Math.Min(*(int*)(b + UNITS), 20000);
            for (int i = 1; i < n; i++)
            {
                byte* u = b + UNITS + (long)i * US;
                if (*(short*)(u + 0x6E4) == 0 || *(short*)(u + 0x6E6) != 59 || *(short*)(u + 0xA82) != 0) continue;
                int o = *(short*)(u + 0x6EE), ux = *(short*)(u + 0x71C), uy = *(short*)(u + 0x71E);
                foreach (var z in _tents)
                {
                    if (z.Player != o || Math.Abs(ux - z.X) > 3 || Math.Abs(uy - z.Y) > 3) continue;
                    int key = i * 16 + o;
                    if (_marked.Contains(key)) break;
                    _marked.Add(key);
                    *(short*)(u + 0xA82) = 21;
                    *(short*)(u + 0xA8A) = (short)*Pl(b, o, 0x2BD8);
                    Log($"[raidtents] player {o} \"{_names[o]}\": ram {i} from the raid tent at {z.X}/{z.Y} → role 21, raid target {*Pl(b, o, 0x2BD8)}.");
                    break;
                }
            }
        }

        // Flood fill from the border of a square (half side h around the keep) inwards over walkable tiles without wall or building
        // (tile flag 0x100 wall, 0x400 building; building map 0x4B6AA50). Reached tiles lie outside the castle: siege engines can
        // get away from there. Courtyard tiles are only reachable through gatehouses (buildings) and stay unmarked.
        private static bool[] _outside = new bool[0];
        private static int _ox0, _oy0, _ow;
        private static void Outside(byte* b, int kx, int ky, int h)
        {
            _ox0 = kx - h; _oy0 = ky - h; _ow = 2 * h + 1;
            if (_outside.Length < _ow * _ow) _outside = new bool[_ow * _ow]; else Array.Clear(_outside, 0, _ow * _ow);
            var q = new Queue<int>();
            for (int i = 0; i < _ow; i++)
            {
                Seed(b, i, 0, q); Seed(b, i, _ow - 1, q); Seed(b, 0, i, q); Seed(b, _ow - 1, i, q);
            }
            while (q.Count > 0)
            {
                int k = q.Dequeue(), lx = k % _ow, ly = k / _ow;
                Seed(b, lx + 1, ly, q); Seed(b, lx - 1, ly, q); Seed(b, lx, ly + 1, q); Seed(b, lx, ly - 1, q);
            }
        }
        private static void Seed(byte* b, int lx, int ly, Queue<int> q)
        {
            if (lx < 0 || ly < 0 || lx >= _ow || ly >= _ow) return;
            int k = ly * _ow + lx;
            if (_outside[k]) return;
            int x = _ox0 + lx, y = _oy0 + ly;
            if (x < 0 || y < 0 || x >= 800 || y >= 800 || b[ONMAP + (long)y * 800 + x] == 0) return;
            long idx = Row(b, y) + (long)x;
            if ((*(uint*)(b + FLAGS + idx * 4) & 0x500) != 0 || *(short*)(b + BLD + idx * 2) != 0) return;   // 0x100 wall, 0x400 building
            _outside[k] = true; q.Enqueue(k);
        }
        private static bool IsOutside(int x, int y)
        {
            int lx = x - _ox0, ly = y - _oy0;
            return lx >= 0 && ly >= 0 && lx < _ow && ly < _ow && _outside[ly * _ow + lx];
        }

        // most common region ≠ 0 on walkable tiles within 15 of the keep
        private static int MainRegion(byte* b, int kx, int ky)
        {
            var count = new Dictionary<int, int>();
            for (int y = ky - 15; y <= ky + 15; y++)
                for (int x = kx - 15; x <= kx + 15; x++)
                {
                    if (x < 0 || y < 0 || x >= 800 || y >= 800 || b[ONMAP + (long)y * 800 + x] == 0) continue;
                    int r = *(short*)(b + REGION + (Row(b, y) + (long)x) * 2);
                    if (r == 0) continue;
                    count.TryGetValue(r, out int c); count[r] = c + 1;
                }
            int best = 0, bc = 0;
            foreach (var kv in count) if (kv.Value > bc) { best = kv.Key; bc = kv.Value; }
            return best;
        }
    }
}
