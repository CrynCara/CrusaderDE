// o_wall_over_workers – Mauern über eigenen Arbeitern ziehen.
// Idee wie Store-Modul „build-over-workers“ (Teil Mauern). Was DE selbst macht (Linienprüfung 0x7A3B0 → 0x5BF80, Bau 0x6F568…0x6F66B):
// Eigene Bauern und Arbeiter sperren die Linie NICHT (Vorschau bleibt grün), aber der Bau nimmt sie weg: Bauern springen ans
// Lagerfeuer (0x19BA40), Arbeiter bekommen Zustand 0x6E (verschwinden, der Betrieb wartet auf Ersatz). Truppen und Tunnelgräber
// sperren die Linie (rot). Diese Funktion lässt Bauern und Arbeiter stattdessen zur Seite treten; Truppen bleiben wie in Vanilla.
// Wer schon auf einer Mauer steht (Kachel-Flag 0x100, Reparatur/Verlängerung), wird nicht angefasst.
// Eigene Umsetzung: SE OnBuildWall (Pre, menschlicher Spieler) bestimmt die Kachelfolge wie Vanilla (erst diagonal, dann gerade)
// und sucht eigene Einheiten darauf. Gibt es welche, wird der Aufruf mit BuildWallsMaximum = 0 leer ausgeführt (nichts gebaut,
// nichts bezahlt) und vorgemerkt. Im nächsten Simulationstakt setzt APIShared UnitRelocationService jede dieser Einheiten auf eine
// freie Nachbarkachel abseits der Linie, danach baut 0x6F230 die Mauer mit den ursprünglichen Werten.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared.Units;
using APIShared.WorldMutations;
using BepInEx.Configuration;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;

namespace UcpDE
{
    internal static unsafe class MauerArbeiter
    {
        internal static int Zurueckgestellt, Versetzt, NichtVersetzt, Gebaut;
        private const string Owner = "xcara.ucpde";
        private const long EIN = 0x67E8400, ROWS = 0x402FF2C, FLAGS = 0x48F71B0, BIDS = 0x4B6AA50, VALID = 0x3A11EA4, KI = 0x8574C44;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long MauerFn(IntPtr tm, int p, int xa, int ya, int xe, int ye, int mapper, int max);
        private static MauerFn _mauer;
        private static byte* _b;
        private static bool _verfuegbar, _eigenerAufruf, _fehler;
        private static ConfigEntry<bool> _log;
        private static readonly List<(int p, int xa, int ya, int xe, int ye, int mapper, int max)> _offen = new List<(int, int, int, int, int, int, int)>();
        private static int _zeilen, _letzterTakt;
        // Typen, die 0x5BF80 auf der Linie duldet (eigene): Bauern, Arbeiter, Händler, Volk
        private static readonly HashSet<int> Arbeiter = new HashSet<int> { 1, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 31, 32, 33, 34, 35, 36, 42, 43, 51, 52, 53, 56, 57, 63, 64, 65, 66 };

        // Unity-Thread beim Start (vor der ersten Mission)
        internal static void Vorbereiten()
        {
            try
            {
                _verfuegbar = UnitRelocationService.EnsureAvailable(Owner, out string grund);
                Plugin.Log.LogInfo("[o_wall_over_workers] UnitRelocationService " + (_verfuegbar ? "ready." : "not available: " + grund));
            }
            catch (Exception e) { Plugin.Log.LogError("[o_wall_over_workers] UnitRelocationService: " + e.Message); }
        }

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _mauer = (MauerFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x6F230), typeof(MauerFn));
            _log = cfg.Bind("WallWorkers", "Log", false, "o_wall_over_workers: log deferred walls and relocated units (max 200 lines).");
            BuildingR3EventHooks.OnBuildWall.Observable.Subscribe(Ereignis);
            SimTakt.Anmelden("mauerarbeiter", Takt, "o_wall_over_workers");
        }

        private static void L(string s) { if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo("[o_wall_over_workers] " + s); }
        private static int Kachel(int x, int y) => (uint)x < 800 && (uint)y < 800 && _b[VALID + y * 800 + x] != 0 ? *(int*)(_b + ROWS + y * 12) + x : 0;

        // Kachelfolge wie 0x6F230: erst diagonal, dann gerade
        // (Treppe 0x1B: je Schritt nur die längere Achse)
        internal static List<(int x, int y)> Linie(int xa, int ya, int xe, int ye, int mapper = 25)
        {
            var l = new List<(int, int)>();
            int x = xa, y = ya;
            l.Add((x, y));
            for (int i = 0; i < 2000 && (x != xe || y != ye); i++)
            {
                if (mapper == 27)
                {
                    if (Math.Abs(xe - x) > Math.Abs(ye - y)) x += Math.Sign(xe - x); else y += Math.Sign(ye - y);
                    l.Add((x, y));
                    continue;
                }
                if (x != xe) x += Math.Sign(xe - x);
                if (y != ye) y += Math.Sign(ye - y);
                l.Add((x, y));
            }
            return l;
        }

        // Kacheln der Linie ohne bestehende Mauer; mit o_wall_any_angle zusätzlich die Bresenham-Kacheln
        private static HashSet<long> Kacheln(int xa, int ya, int xe, int ye, int mapper)
        {
            var menge = new HashSet<long>();
            foreach (var (x, y) in Linie(xa, ya, xe, ye, mapper)) menge.Add(((long)y << 16) | (uint)x);
            if (Mauerwinkel.Linien > 0 && (mapper == 25 || mapper == 46))
            {
                int x = xa, y = ya;
                for (int i = 0; i < 2000 && (x != xe || y != ye); i++)
                {
                    (x, y) = Mauerwinkel.Naechste(xa, ya, xe, ye, x, y);
                    menge.Add(((long)y << 16) | (uint)x);
                }
            }
            return menge;
        }

        private static List<int> Einheiten(int p, HashSet<long> aufLinie)
        {
            var einheiten = new List<int>();
            byte* ein = _b + EIN;
            int n = Math.Min(*(int*)ein, 0x4000);
            for (int i = 1; i < n; i++)
            {
                byte* u = ein + (long)i * 0x490;
                if (*(short*)(u + 0x6E4) != 2 || *(short*)(u + 0x6EE) != p || !Arbeiter.Contains(*(short*)(u + 0x6E6))) continue;
                int x = *(short*)(u + 0x71C), y = *(short*)(u + 0x71E);
                if (!aufLinie.Contains(((long)y << 16) | (ushort)x)) continue;
                int t = Kachel(x, y);
                if (t == 0 || (*(int*)(_b + FLAGS + (long)t * 4) & 0x100) != 0) continue;
                einheiten.Add(i);
            }
            return einheiten;
        }

        private static void Ereignis(BuildWallEventArgs e)
        {
            try
            {
                if (e.Phase != EventHookPhase.Pre || _eigenerAufruf || !_verfuegbar || e.BuildWallsMaximum <= 0) return;
                int p = e.PlayerId;
                if (p < 1 || p > 8 || *(int*)(_b + KI + p * 4) > 0) return;
                int anzahl = Einheiten(p, Kacheln(e.TileXBegin, e.TileYBegin, e.TileXEnd, e.TileYEnd, (int)e.WallType)).Count;
                if (anzahl == 0) return;
                lock (_offen) _offen.Add((p, e.TileXBegin, e.TileYBegin, e.TileXEnd, e.TileYEnd, (int)e.WallType, e.BuildWallsMaximum));
                e.BuildWallsMaximum = 0;
                Zurueckgestellt++;
                L($"wall {e.TileXBegin},{e.TileYBegin} -> {e.TileXEnd},{e.TileYEnd} deferred: {anzahl} own workers in the way");
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_wall_over_workers] " + ex); } }
        }

        private static void Takt(int takt)
        {
            (int p, int xa, int ya, int xe, int ye, int mapper, int max)[] liste;
            bool neu = takt < _letzterTakt;
            _letzterTakt = takt;
            lock (_offen) { if (neu) _offen.Clear(); if (_offen.Count == 0) return; liste = _offen.ToArray(); _offen.Clear(); }
            try
            {
                foreach (var a in liste)
                {
                    var aufLinie = Kacheln(a.xa, a.ya, a.xe, a.ye, a.mapper);
                    var belegt = new HashSet<long>();
                    // neu bestimmen: in dem einen Takt kann jemand weg- oder dazugelaufen sein
                    foreach (int i in Einheiten(a.p, aufLinie)) Versetzen(i, a.p, aufLinie, belegt);
                    // Bezahlbare Anzahl und Treppenhöhe bestimmt 0x6F230 selbst neu (0xCF640, 0x7A3B0)
                    _eigenerAufruf = true;
                    try { _mauer(new IntPtr(_b + 0x405EDB0), a.p, a.xa, a.ya, a.xe, a.ye, a.mapper, a.max); }
                    finally { _eigenerAufruf = false; }
                    Gebaut++;
                    L($"wall {a.xa},{a.ya} -> {a.xe},{a.ye} rebuilt");
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_wall_over_workers] tick: " + ex); } }
        }

        // auch für Tueren (Stufe B): Einheit i genau auf (x, y) setzen (Simulationstakt)
        internal static bool Versetze(int i, int p, int x, int y)
        {
            if (!_verfuegbar || _b == null) return false;
            byte* u = _b + EIN + (long)i * 0x490;
            if (!WorldMutationEvents.TryGetCurrentWorld(out long sitzung, out long gen)) return false;
            var req = new UnitRelocationRequest(sitzung, gen, i, (uint)*(int*)(u + 0x6F0), (eChimps)(*(short*)(u + 0x6E6)), p, x, y);
            return UnitRelocationService.TryRelocate(Owner, req, out UnitRelocationResult res, out _) && res.Status == UnitRelocationStatus.VerifiedRelocated;
        }

        internal static void Basis(IntPtr basis) { if (_b == null) _b = (byte*)basis; }

        private static void Versetzen(int i, int p, HashSet<long> aufLinie, HashSet<long> belegt)
        {
            byte* u = _b + EIN + (long)i * 0x490;
            if (*(short*)(u + 0x6E4) != 2) return;
            int ux = *(short*)(u + 0x71C), uy = *(short*)(u + 0x71E);
            for (int r = 1; r <= 3; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        int x = ux + dx, y = uy + dy, t = Kachel(x, y);
                        long k = ((long)y << 16) | (uint)x;
                        if (t == 0 || aufLinie.Contains(k) || belegt.Contains(k)) continue;
                        if ((*(int*)(_b + FLAGS + (long)t * 4) & (0x100 | 0x10000400 | 0x4A5014B1)) != 0 || *(short*)(_b + BIDS + (long)t * 2) != 0) continue;
                        if (!WorldMutationEvents.TryGetCurrentWorld(out long sitzung, out long gen)) { NichtVersetzt++; return; }
                        var req = new UnitRelocationRequest(sitzung, gen, i, (uint)*(int*)(u + 0x6F0), (eChimps)(*(short*)(u + 0x6E6)), p, x, y);
                        bool ok = UnitRelocationService.TryRelocate(Owner, req, out UnitRelocationResult res, out string grund);
                        if (ok && res.Status == UnitRelocationStatus.VerifiedRelocated) { belegt.Add(k); Versetzt++; L($"unit {i} (type {*(short*)(u + 0x6E6)}) {ux},{uy} -> {x},{y}"); return; }
                        L($"unit {i} not relocated ({res.Status}): {grund}");
                        NichtVersetzt++;
                        return;
                    }
            NichtVersetzt++;
        }
    }
}
