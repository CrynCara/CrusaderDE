// Redirection of raid targets, runs on the simulation thread.
using System;
using System.Runtime.InteropServices;

namespace xCara.NearestRaidTargetDE
{
    internal static unsafe class Raid
    {
        internal const long F_ORDER = 0x199C70, F_CHOOSE = 0x2C620, F_AT_BUILDING = 0x0DECE0, SEARCH = 0x60AD660;
        private const long PB = 0x379ADD0, UNITS = 0x67E8400, BUILDINGS = 0x64CCBB0, GROUPS = 0x7CC6720, AILINEUP = 0x8574C44;
        private const int PS = 0x583C, US = 0x490, BS = 0x32C, GS = 0x688;
        // player block
        private const int P_CHAR = 0x2300, P_TARGET = 0x2BD4, P_LIST = 0x35BC, P_LIST_N = 0x3684, P_RAIDGROUPS = 0x4A08, P_RAIDGROUPS_ID = 0x4DC8;
        // building (from manager + n·0x32C)
        private const int B_OWNER = 0x132, B_STATE = 0x12C, B_TYPE = 0x12E, B_ID = 0x134, B_X = 0x14A, B_Y = 0x14C, B_SIZE = 0x154, B_LOCK = 0x31A;
        // group
        private const int G_ID = 0x34, G_TARGET = 0x64C, G_TARGET_ID = 0x650;
        // unit
        private const int U_ALIVE = 0x6E4, U_OWNER = 0x6EE, U_X = 0x71C, U_Y = 0x71E, U_TRIBE = 0x930;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void OrderFn(IntPtr units, int group, int order, int building, int id, int zero5);
        private static OrderFn _order;
        // 0x0DECE0(0x60AD660, unit, building, &hitTile): tile next to the building that the unit can reach (regions/gates via 0x0E2610), else 0
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AtBuildingFn(IntPtr search, int unit, int building, int* hitTile);
        private static AtBuildingFn _atBuilding;

        private static readonly int[,] _seen = new int[9, 6], _seenId = new int[9, 6];
        private static int _lastTick = int.MinValue, _logs, _redirected;
        private static readonly string[] _names = new string[9];
        private static readonly bool[] _allowed = new bool[9];

        // original bytes at the places whose meaning the mod relies on (order 9 with building at 0x3E4A5, target store 0x3E4BA)
        internal static bool Check(long b)
        {
            byte[] expected = { 0xE8, 0xC6, 0xB7, 0x15, 0x00 };   // 0x3E4A5: call 0x199C70
            byte[] expected2 = { 0x66, 0x45, 0x89, 0xA4, 0x0F, 0x4C, 0x06, 0x00, 0x00 };   // 0x3E4BA: mov [r15+rcx+64Ch], r12w
            for (int i = 0; i < expected.Length; i++)
                if (((byte*)(b + 0x3E4A5))[i] != expected[i]) { Plugin.Log.LogError("Game version does not match (0x3E4A5) – Nearest Raid Target stays off."); return false; }
            for (int i = 0; i < expected2.Length; i++)
                if (((byte*)(b + 0x3E4BA))[i] != expected2[i]) { Plugin.Log.LogError("Game version does not match (0x3E4BA) – Nearest Raid Target stays off."); return false; }
            _order = (OrderFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + F_ORDER), typeof(OrderFn));
            _atBuilding = (AtBuildingFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + F_AT_BUILDING), typeof(AtBuildingFn));
            Plugin.Log.LogInfo($"Ready (mode {Plugin.Mode.Value}, OnlyFor \"{Plugin.OnlyFor.Value}\").");
            return true;
        }

        private static byte* Player(byte* b, int p) => b + PB + (long)p * PS;
        private static byte* Building(byte* b, int n) => b + BUILDINGS + (long)n * BS;
        private static byte* Group(byte* b, int g) => b + GROUPS + (long)g * GS;

        internal static void Tick(long baseAdr, int tick)
        {
            byte* b = (byte*)baseAdr;
            try
            {
                if (tick < _lastTick || _lastTick == int.MinValue) { Array.Clear(_seen, 0, _seen.Length); Array.Clear(_seenId, 0, _seenId.Length); Array.Clear(_names, 0, 9); }
                _lastTick = tick;
                if (tick % 20 != 0) return;   // twice a second is enough; the AI tick is about 5 s
                for (int p = 1; p <= 8; p++)
                {
                    byte* sp = Player(b, p);
                    if (*(int*)(b + AILINEUP + p * 4) <= 0 || *(int*)(sp + P_CHAR) == 0) continue;
                    if (!Allowed(p, tick)) continue;
                    for (int k = 0; k < 6; k++)
                    {
                        int g = *(short*)(sp + P_RAIDGROUPS + 2 * k);
                        if (g <= 0) continue;
                        byte* gr = Group(b, g);
                        if (*(int*)(gr + G_ID) != *(int*)(sp + P_RAIDGROUPS_ID + 4 * k)) continue;
                        int target = *(short*)(gr + G_TARGET), targetId = *(int*)(gr + G_TARGET_ID);
                        if (target == _seen[p, k] && targetId == _seenId[p, k]) continue;
                        _seen[p, k] = target; _seenId[p, k] = targetId;
                        if (target <= 0 || *(int*)(Building(b, target) + B_ID) != targetId) continue;
                        Redirect(b, p, k, g, target, tick);
                    }
                }
            }
            catch (Exception e) { if (_logs++ < 10) Plugin.Log.LogError("[tick] " + e); }
        }

        private static bool Allowed(int p, int tick)
        {
            string list = Plugin.OnlyFor.Value;
            if (string.IsNullOrWhiteSpace(list)) return true;
            if (_names[p] == null || (_names[p] == "" && tick % 400 == 0))
            {
                _names[p] = AiName(p);
                _allowed[p] = false;
                foreach (string n in list.Split(';'))
                    if (n.Trim().Length > 0 && string.Equals(n.Trim(), _names[p], StringComparison.OrdinalIgnoreCase)) _allowed[p] = true;
                Write($"Player {p}: AI lord \"{_names[p]}\" – {(_allowed[p] ? "redirect" : "unchanged")}.");
            }
            return _allowed[p];
        }

        private static string AiName(int p)
        {
            try
            {
                var t = Type.GetType("SHCDESE.API.GameAIManagerAPI, SHCDESE");
                object inst = t?.GetProperty("Instance")?.GetValue(null);
                return t?.GetMethod("GetCustomAILordNameByPlayerId")?.Invoke(inst, new object[] { p }) as string ?? "";
            }
            catch { return ""; }
        }

        private static void Redirect(byte* b, int p, int k, int g, int target, int tick)
        {
            // centre of the squad: living units of the owner in group g
            int n = Math.Min(*(int*)(b + UNITS), 20000), count = 0, member = 0;
            long sx = 0, sy = 0;
            for (int i = 1; i < n; i++)
            {
                byte* u = b + UNITS + (long)i * US;
                if (*(short*)(u + U_TRIBE) != g || *(short*)(u + U_ALIVE) == 0 || *(short*)(u + U_OWNER) != p) continue;
                sx += *(ushort*)(u + U_X); sy += *(ushort*)(u + U_Y); count++;
                if (member == 0) member = i;
            }
            if (count == 0) return;
            int mx = (int)(sx / count), my = (int)(sy / count);

            int enemy = *(short*)(Building(b, target) + B_OWNER);   // owner of the building the game chose (raid target player)
            if (enemy < 1 || enemy > 8) enemy = *(int*)(Player(b, p) + P_TARGET);
            if (enemy < 1 || enemy > 8) return;
            byte* es = Player(b, enemy);
            int type = *(short*)(Building(b, target) + B_TYPE);
            bool all = string.Equals(Plugin.Mode.Value, "All", StringComparison.OrdinalIgnoreCase);
            // candidates sorted by straight distance, then checked in order whether the squad can reach the building (0x0DECE0)
            long oldD = Distance(b, target, mx, my);
            var candidates = new System.Collections.Generic.List<(long D, int Building)> { (oldD, target) };
            int length = Math.Min(*(int*)(es + P_LIST_N), 200);
            for (int j = 0; j < length; j++)
            {
                int building = *(short*)(es + P_LIST + 2 * j);
                if (building <= 0 || building == target) continue;
                byte* bb = Building(b, building);
                if (*(short*)(bb + B_STATE) == 0 || *(short*)(bb + B_LOCK) != 0) continue;   // like 0x3E413: no locked targets
                if (!all && *(short*)(bb + B_TYPE) != type) continue;
                candidates.Add((Distance(b, building, mx, my), building));
            }
            candidates.Sort((x, y) => x.D.CompareTo(y.D));
            int best = 0, checkedCount = 0; long bestD = 0;
            foreach (var c in candidates)
            {
                if (checkedCount++ >= Plugin.MaxChecks.Value) break;
                int hit = 0;
                if (_atBuilding(new IntPtr((long)b + SEARCH), member, c.Building, &hit) > 0) { best = c.Building; bestD = c.D; break; }
            }
            if (best == 0) { Write($"Player {p}, squad {k} (group {g}, {count} units at {mx}/{my}): no reachable building among the {checkedCount} nearest – target {target} stays (game)."); return; }
            if (best == target) { Write($"Player {p}, squad {k} (group {g}, {count} units at {mx}/{my}): target {target} (type {type}, distance {Math.Sqrt(oldD):0}) is already the nearest."); return; }

            int id = *(int*)(Building(b, best) + B_ID);
            _order(new IntPtr((long)b + UNITS), g, 9, best, id, 0);
            byte* gr = Group(b, g);
            *(short*)(gr + G_TARGET) = (short)best;
            *(int*)(gr + G_TARGET_ID) = id;
            _seen[p, k] = best; _seenId[p, k] = id;
            _redirected++;
            Write($"Player {p}, squad {k} (group {g}, {count} units at {mx}/{my}) → player {enemy}: target {target} (type {type}, distance {Math.Sqrt(oldD):0}) "
                + $"redirected to {best} (type {*(short*)(Building(b, best) + B_TYPE)}, distance {Math.Sqrt(bestD):0}). Tick {tick}, total {_redirected}.");
        }

        private static long Distance(byte* b, int building, int x, int y)
        {
            byte* bb = Building(b, building);
            int size = Math.Max(1, Math.Min(*(int*)(bb + B_SIZE), 20));
            long dx = *(ushort*)(bb + B_X) + size / 2 - x, dy = *(ushort*)(bb + B_Y) + size / 2 - y;
            return dx * dx + dy * dy;
        }

        private static void Write(string text)
        {
            if (!Plugin.LogDetails.Value || _logs >= 400) return;
            _logs++;
            Plugin.Log.LogInfo(text);
        }
    }
}
