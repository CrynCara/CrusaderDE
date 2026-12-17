// UcpDE – UCP3 Improved Tunnelers, Teil „Tunnel treffen sich / verteilen sich“ (Funktion ai_tunnel_meeting).
//
// Stufe 1 (0.10.0): alle Tunnel gegen denselben Spieler graben zum selben Treffpunkt.
// Stufe 2 (0.16.0): ein C#-Rückruf (Datenblock TUNFN) in der Trefferstelle 0xF17C4 der Flächensuche 0xF1400 entscheidet,
// ob eine gefundene Mauer-/Gebäudekachel als Tunnelziel gilt. Verworfene Treffer laufen bei 0xF1626 normal weiter (die
// Suche breitet sich weiter aus und findet die nächste Kachel). Nur so bleibt der Tunnelweg gültig: 0x196280 (Modus 2)
// folgt der Abstandskarte 0x5225B10 dieser Suche – ein nachträglich geändertes Ziel lässt den Tunnel sofort am Eingang
// einstürzen (K1-Läufe TS3/TS4, betraf auch Stufe 1).
// Nur Suchen eines lebenden Tunnelgräbers (aktuelle Einheit 0x9302C4, Typ 5) zählen: Zustand 9 = Erstsuche ab dem
// Eingang (Suchstart = Eingang +0x2BC/+0x2BE), Zustand 3 = Folgesuche vom Standort nach Ankunft auf Schutt. Alle anderen
// Aufrufer (z. B. Bauplatzprüfung der Tunnelbaustelle) bleiben Vanilla.
// Treffpunkt: je Zielspieler einer; liegt er höchstens [Tunnel] TreffpunktAbstand (Folgesuche: 6) Felder vom Suchstart,
// gelten nur Treffer im Umkreis VerteilRadius um ihn. Fällt er, legt Takt() den nächsten nach innen (Lagerfeuer/Bergfried).
// Verteilen: eine von einem anderen lebenden Tunnel reservierte Kachel wird verworfen – jeder Tunnel gräbt zu einer eigenen.
// Beim letzten Suchversuch (Eingang +0x2B8 ≥ 5, Umkreis 80) wird jeder Treffer angenommen, sonst gäbe der Tunnel auf.
// Eigene Umsetzung nach daten\261208_RE_Tunnel2.md (Abschnitt 4); kein UCP3-Code.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Tunnelziel
    {
        private const long FLAGS = 0x48F71B0, BIDS = 0x4B6AA50, BUILDINGS = 0x64CCBB0, VALID = 0x3A11EA4, ROWS = 0x402FF2C, WOWNER = 0x4E79D90;
        private const long UNITS = 0x67E8400, PF = 0x60AD660, CURUNIT = 0x9302C4;
        private const int BS = 0x32C, B_STATE = 0x12C, B_TYPE = 0x12E, B_OWNER = 0x132, B_X = 0x14A, B_Y = 0x14C, MAP = 800, US = 0x490;
        private static readonly bool[] _fort = new bool[512];
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TrefferFn(int kachel, int x, int y);
        private static TrefferFn _fn;
        private static ConfigEntry<bool> _weiter, _verteilen, _log;
        private static ConfigEntry<int> _radius, _vRadius, _abstand;
        private static byte* _b;
        private static int _logs, _letzterTakt;
        private static bool _fehler;
        // Treffpunkt je Zielspieler 1..8
        private static readonly int[] _mx = new int[9], _my = new int[9], _mt = new int[9];
        private static readonly Dictionary<int, long> _reserviert = new Dictionary<int, long>();   // Kachel → (Index << 32 | UID)
        internal static int Neu, Treff, Fern, Verteilt, Weitergeschickt, Weitergefuehrt, Freigegeben, Aufrufe0, Aufrufe1, Abgelehnt, Hits;
        internal static readonly List<int> ZielKacheln = new List<int>();   // für den Test: zuletzt vergebene Zielkacheln (höchstens 64)

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _log = cfg.Bind("Tunnels", "MeetingLog", true, "ai_tunnel_meeting: write new/released meeting points and distributions to the log (max 300 lines).");
            _weiter = cfg.Bind("Tunnels", "NextTowardsCampfire", true, "ai_tunnel_meeting: when the meeting point falls, the next standing fortification of the enemy towards his campfire (otherwise keep) becomes the new meeting point.");
            _radius = cfg.Bind("Tunnels", "NextRadius", 12, "ai_tunnel_meeting: the next fortification is searched this many tiles around the fallen meeting point.");
            _verteilen = cfg.Bind("Tunnels", "Spread", true, "ai_tunnel_meeting stage 2: each tunnel gets its own fortification tile near the target (instead of all the same one).");
            _vRadius = cfg.Bind("Tunnels", "SpreadRadius", 3, new ConfigDescription("ai_tunnel_meeting: radius (tiles) around the target in which free fortification tiles are searched.", new AcceptableValueRange<int>(0, 8)));
            _abstand = cfg.Bind("Tunnels", "MeetingDistance", 80, new ConfigDescription("ai_tunnel_meeting: the meeting point only counts if it is at most this many tiles (per axis) away from the tunnel.", new AcceptableValueRange<int>(10, 200)));
            foreach (int f in new[] { 45, 46, 47, 48, 74, 75, 76, 77, 78 }) _fort[f] = true;
            _fn = Treffer;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
            SimTakt.Anmelden("tunnel-meeting", Takt, "ai_tunnel_meeting");
            Plugin.Log.LogInfo("[ai_tunnel_meeting] active (callback, distribute " + (_verteilen.Value ? "on" : "off") + ").");
        }

        private static void L(string s) { if (_log.Value && _logs < 300) { _logs++; Plugin.Log.LogInfo("[ai_tunnel_meeting] " + s); } }

        private static int Kachel(int x, int y)
        {
            if ((uint)x >= MAP || (uint)y >= MAP || _b[VALID + y * MAP + x] == 0) return 0;
            return *(int*)(_b + ROWS + y * 12) + x;
        }

        // Rückruf aus der Trefferstelle 0xF17C4 der Flächensuche 0xF1400 (Simulations-Thread): 1 = Treffer annehmen,
        // 0 = verwerfen (die Suche läuft dann bei 0xF1626 weiter und findet die nächste Kachel – der Tunnelweg 0x196280
        // folgt der Abstandskarte dieser Suche, darum darf das Ziel nur hier und nicht danach geändert werden; Läufe TS3/TS4).
        private static int Treffer(int tile, int x, int y)
        {
            try
            {
                Hits++;
                int idx = *(int*)(_b + CURUNIT);
                if (idx <= 0 || idx >= 0x4000) return 1;
                byte* e = _b + UNITS + (long)idx * US;
                if (*(short*)(e + 0x6E6) != 5 || *(short*)(e + 0x6E4) != 2) return 1;
                int st = *(short*)(e + 0x918);
                byte* pf = _b + PF;
                int ox = *(short*)(pf + 0x32BE2C), oy = *(short*)(pf + 0x28F3EC);
                bool letzter; int lim;
                if (st == 9)
                {
                    int bid = *(short*)(e + 0x990);
                    if (bid <= 0) return 1;
                    byte* g = _b + BUILDINGS + (long)bid * BS;
                    if (*(short*)(g + 0x2BC) != ox || *(short*)(g + 0x2BE) != oy) return 1;   // nicht die Tunnelsuche
                    letzter = *(int*)(g + 0x2B8) >= 5;   // letzter Versuch (Umkreis 80): alles annehmen, sonst gibt der Tunnel auf
                    lim = _abstand.Value;
                    if (Aufrufe0++ < 0) Aufrufe0 = 0;
                }
                else if (st == 3)
                {
                    if (*(short*)(e + 0x71C) != ox || *(short*)(e + 0x71E) != oy) return 1;
                    letzter = false; lim = 6;   // Folgesuche 0x187E20 hat Umkreis 6
                    if (Aufrufe1++ < 0) Aufrufe1 = 0;
                }
                else return 1;
                int p = Besitzer(tile);
                if (p < 1 || p > 8) return 1;
                int uid = *(int*)(e + 0x6F0);
                int r = _vRadius.Value;
                if (!letzter && _mt[p] != 0 && Steht(_mt[p]) && Math.Abs(_mx[p] - ox) <= lim && Math.Abs(_my[p] - oy) <= lim
                    && Math.Max(Math.Abs(x - _mx[p]), Math.Abs(y - _my[p])) > r)
                { Abgelehnt++; return 0; }
                if (!letzter && _verteilen.Value && _reserviert.TryGetValue(tile, out long res) && (int)res != uid && Lebt(res))
                { Verteilt++; return 0; }   // Kachel gehört schon einem anderen lebenden Tunnel
                bool zumTreffpunkt = _mt[p] != 0 && Math.Max(Math.Abs(x - _mx[p]), Math.Abs(y - _my[p])) <= r;
                if (_mt[p] == 0)
                {
                    _mx[p] = x; _my[p] = y; _mt[p] = tile; Neu++;
                    L($"new meeting point against player {p} at {x},{y} (tile {tile})");
                }
                else if (zumTreffpunkt) Treff++; else Fern++;
                _reserviert[tile] = ((long)idx << 32) | (uint)uid;
                if (st == 3) Weitergeschickt++;
                lock (ZielKacheln) { if (ZielKacheln.Count < 64) ZielKacheln.Add(tile); }
                L($"tunnel {idx} (UID {uid}, state {st}{(letzter ? ", last attempt" : "")}) against player {p}: target {x},{y} (tile {tile}), rejected so far {Abgelehnt}");
                return 1;
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_tunnel_meeting] callback: " + ex); } return 1; }
        }

        // Festungskachel an der Front: mindestens ein Nachbar (4er) ist freier Boden (keine Mauer, kein Gebäude) – sonst lehnt
        // der Tunnelweg 0x196280 das Ziel ab und der Tunnel stürzt am Eingang ein (Lauf TS3).
        private static bool Front(int x, int y)
        {
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int t = Kachel(x + dx, y + dy);
                if (t == 0) continue;
                if ((*(int*)(_b + FLAGS + (long)t * 4) & 0x100) == 0 && *(short*)(_b + BIDS + (long)t * 2) <= 0) return true;
            }
            return false;
        }

        private static int Besitzer(int tile)
        {
            if (tile <= 0 || tile >= MAP * MAP) return 0;
            int flags = *(int*)(_b + FLAGS + (long)tile * 4);
            if ((flags & 0x100) != 0) return (_b[WOWNER + tile] & 7) + 1;
            int id = *(short*)(_b + BIDS + (long)tile * 2);
            return id > 0 ? *(short*)(_b + BUILDINGS + (long)id * BS + B_OWNER) : 0;
        }

        private static bool Lebt(long res)
        {
            long i = res >> 32;
            if (i <= 0 || i >= 0x4000) return false;
            byte* u = _b + UNITS + i * US;
            return *(int*)(u + 0x6F0) == (int)res && *(short*)(u + 0x6E4) == 2 && *(short*)(u + 0x6E6) == 5;
        }

        private static bool Fest(int p, int tile)
        {
            int flags = *(int*)(_b + FLAGS + (long)tile * 4);
            if ((flags & 0x100) != 0) return (flags & 2) == 0 && (_b[WOWNER + tile] & 7) + 1 == p;
            int id = *(short*)(_b + BIDS + (long)tile * 2);
            if (id <= 0) return false;
            byte* g = _b + BUILDINGS + (long)id * BS;
            int t = *(short*)(g + B_TYPE);
            return *(short*)(g + B_STATE) == 2 && *(short*)(g + B_OWNER) == p && t >= 0 && t < 512 && _fort[t];
        }

        private static void Takt(int tick)
        {
            try
            {
                if (tick < 0) return;
                bool neueMission = tick < _letzterTakt;
                _letzterTakt = tick;
                if (neueMission) { Array.Clear(_mt, 0, 9); _reserviert.Clear(); return; }
                if (tick % 200 == 0 && _reserviert.Count > 0)
                {
                    var weg = new List<int>();
                    foreach (var kv in _reserviert) if (!Lebt(kv.Value)) weg.Add(kv.Key);
                    foreach (int k in weg) _reserviert.Remove(k);
                }
                if (tick % 400 == 0 && (Neu | Treff | Fern | Verteilt) != 0)
                    L($"counters: hits {Hits}, tunnel searches {Aufrufe0}/{Aufrufe1}, rejected {Abgelehnt}, new meeting points {Neu}, to meeting point {Treff}, too far/fallen {Fern}, distributed {Verteilt}, forwarded {Weitergeschickt}");
                for (int p = 1; p <= 8; p++)
                {
                    if (_mt[p] == 0) continue;
                    if (tick % 80 != p * 9 % 80) continue;   // je Spieler alle 2 s, gestaffelt
                    if (Steht(_mt[p])) continue;
                    if (_weiter.Value && Weiter(p, _mx[p], _my[p], out int nx, out int ny, out int nt, out string grund))
                    {
                        L($"meeting point against player {p} at {_mx[p]},{_my[p]} fell – moving further in: {nx},{ny} (tile {nt}, {grund})");
                        _mx[p] = nx; _my[p] = ny; _mt[p] = nt;
                        Weitergefuehrt++;
                        continue;
                    }
                    L($"meeting point against player {p} at {_mx[p]},{_my[p]} fell – free for the next tunnel");
                    _mt[p] = 0;
                    Freigegeben++;
                }
            }
            catch (Exception ex) { if (_logs++ < 5) Plugin.Log.LogError("[ai_tunnel_meeting] " + ex); }
        }

        // Lagerfeuer (Typ 55) des Spielers, sonst Bergfried (40–44)
        private static bool Mitte(int p, out int cx, out int cy)
        {
            cx = cy = 0;
            byte* basis = _b + BUILDINGS;
            int n = *(int*)(basis + 0x50);
            if (n > 20000) n = 20000;
            int bergX = -1, bergY = -1;
            for (int i = 1; i < n; i++)
            {
                byte* g = basis + (long)i * BS;
                if (*(short*)(g + B_STATE) != 2 || *(short*)(g + B_OWNER) != p) continue;
                int t = *(short*)(g + B_TYPE);
                if (t == 55) { cx = *(short*)(g + B_X); cy = *(short*)(g + B_Y); return true; }
                if (t >= 40 && t <= 44 && bergX < 0) { bergX = *(short*)(g + B_X); bergY = *(short*)(g + B_Y); }
            }
            if (bergX < 0) return false;
            cx = bergX; cy = bergY;
            return true;
        }

        // nächste stehende Festung des Spielers p im Umkreis des gefallenen Treffpunkts, möglichst nah am Lagerfeuer
        private static bool Weiter(int p, int ox, int oy, out int bx, out int by, out int bt, out string grund)
        {
            bx = by = bt = 0; grund = "";
            if (!Mitte(p, out int cx, out int cy)) { grund = "no campfire/keep"; return false; }
            int r = Math.Max(3, _radius.Value), best = int.MaxValue;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = ox + dx, y = oy + dy, tile = Kachel(x, y);
                    if (tile == 0 || !Fest(p, tile)) continue;
                    int d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (d < best) { best = d; bx = x; by = y; bt = tile; }
                }
            if (bt == 0) { grund = "no fortification in range"; return false; }
            grund = $"campfire {cx},{cy}, distance {(int)Math.Sqrt(best)}";
            return true;
        }

        private static bool Steht(int tile)
        {
            if ((uint)tile >= 800 * 800 || tile == 0) return false;
            int flags = *(int*)(_b + FLAGS + (long)tile * 4);
            if ((flags & 0x100) != 0) return true;   // Mauer
            int id = *(short*)(_b + BIDS + (long)tile * 2);
            if (id <= 0) return false;
            return *(short*)(_b + BUILDINGS + (long)id * BS + B_STATE) == 2;
        }
    }
}
