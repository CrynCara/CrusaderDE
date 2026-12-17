// o_wall_flow und o_wall_repair_only – Mauern fließen um Hindernisse; Start auf beschädigter Mauer repariert nur.
// Idee wie UCP3 „Smarter Walls“ (nur README gelesen), eigene Umsetzung. Beide brauchen o_wall_any_angle: dessen drei Schritt-Hooks
// (Linienprüfung 0x7A82C, Vorschau 0x61466, Bau 0x6F854) fragen Mauerwinkel.Schritt, und der fragt zuerst hier nach der nächsten Kachel.
// Route (nur Mauer 0x19, Holzwand 0x2E, Zinne 0x1A):
//  – Fluss: Bresenham-Linie A → E; liegt eine gesperrte Kachel darauf (Baum/heile Mauer nur wenn eingeschaltet), Wegsuche A* mit 8 Nachbarn,
//    je Kachel 1000 (+1 schräg) + Abstand zur Geraden. Ob eine Kachel frei ist, sagt das Spiel selbst: 0x7A3B0 mit Start = Ende.
//    Start und Ende bleiben, wo der Spieler sie hinsetzt. Kein Weg → Linie wie bisher (rot).
//  – Nur reparieren: Start auf eigener beschädigter Mauer → Route sind nur die beschädigten Mauerkacheln auf der Linie; das Linienende
//    wird auf die letzte davon gezogen (Vorschau: Hook 0x941D8 im Vorschau-Aufruf 0x94120, Bau: SE OnBuildWall Pre).
// Der Spielbefehl enthält nur Start/Ende; jeder Rechner rechnet die Route beim Bau aus den Kartendaten (im Mehrspieler alle gleich einstellen).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;

namespace UcpDE
{
    internal static unsafe class Mauerfluss
    {
        internal const int KEINE = -2;
        internal static bool Aktiv => _fluss || _nur;
        internal static int Routen, Umwege, OhneWeg, NurReparatur;   // für den Test

        private const long TM = 0x405EDB0, FLAGS = 0x48F71B0, SCHADEN = 0x5001730, BESITZER = 0x4E79D90, ROWS = 0x402FF2C, VALID = 0x3A11EA4,
                           OBJEKT = 0x4ACE010, VA = 0x60AD484, VMAPPER = 0x60AD45C, SPIELER = 0x88E3D70;
        private const int MAXPRUEF = 3000;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long PruefFn(IntPtr tm, int p, int xA, int yA, int xE, int yE, int mapper);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void EndeFn();
        private static PruefFn _pruefe;
        private static EndeFn _ende;
        private static byte* _b;
        private static bool _fluss, _nur, _fehler, _abonniert;
        private static ConfigEntry<bool> _baeume, _mauern;

        private class Linie
        {
            public int P, XA, YA, XE, YE, M, Zeit;
            public Dictionary<int, int> Weiter;   // Kachel (y << 16 | x) → nächste; null = keine eigene Route
            public bool Passt(int p, int xa, int ya, int xe, int ye, int m) => P == p && XA == xa && YA == ya && XE == xe && YE == ye && M == m;
        }
        private static Linie _bau, _vorschau;

        private static void Gemeinsam(IntPtr basis)
        {
            if (_abonniert) return;
            _abonniert = true;
            _b = (byte*)basis;
            _pruefe = (PruefFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x7A3B0), typeof(PruefFn));
            BuildingR3EventHooks.OnBuildWall.Observable.Subscribe(Ereignis);
        }

        internal static void StartenFluss(IntPtr basis, ConfigFile cfg)
        {
            _baeume = cfg.Bind("Walls", "FlowAroundTrees", true, "o_wall_flow: walls also go around trees instead of clearing them (start and end excepted).");
            _mauern = cfg.Bind("Walls", "FlowAroundWalls", true, "o_wall_flow: walls and crenels also go around intact walls, stairs and crenels (start and end excepted).");
            Gemeinsam(basis);
            _fluss = true;
            Plugin.Log.LogInfo("[o_wall_flow] active (works only together with o_wall_any_angle).");
        }

        internal static void StartenNurReparatur(IntPtr basis, long fnZelle)
        {
            Gemeinsam(basis);
            _ende = VorschauEnde;
            _nur = true;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_ende).ToInt64();
            Plugin.Log.LogInfo("[o_wall_repair_only] active (works only together with o_wall_any_angle).");
        }

        // ------------------------------------------------------------ Karte
        private static bool Da(int x, int y) => (uint)x < 800 && (uint)y < 800 && _b[VALID + y * 800 + x] != 0;
        private static int Kachel(int x, int y) => *(int*)(_b + ROWS + y * 12) + x;
        private static int Fl(int t) => *(int*)(_b + FLAGS + (long)t * 4);

        // eigene beschädigte Mauer (auch Treppe/Zinne), kein Turm/Gebäude
        internal static bool Beschaedigt(int x, int y, int p)
        {
            if (!Da(x, y)) return false;
            int t = Kachel(x, y);
            return (Fl(t) & 0x10000500) == 0x100 && _b[SCHADEN + t] != 0 && (_b[BESITZER + t] & 7) + 1 == p;
        }

        // ------------------------------------------------------------ Hooks
        // aus Mauerwinkel.Schritt: nächste Kachel (y << 16 | x), −1 = Vanilla-Schritt, KEINE = keine eigene Route (weiter mit Bresenham)
        internal static int Schritt(int x, int y, int xE, int yE, int modus)
        {
            Linie l = null;
            if (_bau != null && _bau.XE == xE && _bau.YE == yE) l = _bau;
            else if (modus != 0)
            {
                int* v = (int*)(_b + VA);
                int m = *(short*)(_b + VMAPPER);
                if (v[2] == xE && v[3] == yE && Mapper(m)) l = Vorschau(*(int*)(_b + SPIELER), v[0], v[1], xE, yE, m);
            }
            if (l?.Weiter == null) return KEINE;
            return l.Weiter.TryGetValue((y << 16) | x, out int n) ? n : -1;
        }

        private static bool Mapper(int m) => m == 0x19 || m == 0x2E || m == 0x1A;

        private static void Ereignis(BuildWallEventArgs e)
        {
            try
            {
                if (e.Phase != EventHookPhase.Pre) { _bau = null; return; }
                _bau = null;
                int m = (int)e.WallType;
                if (!Mapper(m) || e.BuildWallsMaximum <= 0) return;
                if (_nur && Reparaturlinie(e.TileXBegin, e.TileYBegin, e.TileXEnd, e.TileYEnd, e.PlayerId, m, out int xe, out int ye))
                {
                    if (xe != e.TileXEnd) e.TileXEnd = xe;
                    if (ye != e.TileYEnd) e.TileYEnd = ye;
                }
                _ok.Clear();
                _bau = Berechne(e.PlayerId, e.TileXBegin, e.TileYBegin, e.TileXEnd, e.TileYEnd, m);
                _ok.Clear();
            }
            catch (Exception ex) { _bau = null; Melden(ex); }
        }

        private static void VorschauEnde()
        {
            try
            {
                int m = *(int*)(_b + VMAPPER);
                int* v = (int*)(_b + VA);
                if (Reparaturlinie(v[0], v[1], v[2], v[3], *(int*)(_b + SPIELER), m, out int xe, out int ye)) { v[2] = xe; v[3] = ye; }
            }
            catch (Exception ex) { Melden(ex); }
        }

        private static void Melden(Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_wall_flow] " + ex); } }

        // Start auf eigener beschädigter Mauer (Mauer/Holzwand)? Dann letzte beschädigte Kachel auf der Linie liefern
        private static bool Reparaturlinie(int xA, int yA, int xE, int yE, int p, int m, out int xe, out int ye)
        {
            xe = xE; ye = yE;
            if (!_nur || (m != 0x19 && m != 0x2E) || !Da(xE, yE) || !Beschaedigt(xA, yA, p)) return false;
            xe = xA; ye = yA;
            foreach (var (x, y) in Gerade(xA, yA, xE, yE)) if (Beschaedigt(x, y, p)) { xe = x; ye = y; }
            return true;
        }

        private static List<(int x, int y)> Gerade(int xA, int yA, int xE, int yE)
        {
            var l = new List<(int x, int y)> { (xA, yA) };
            int x = xA, y = yA;
            for (int i = 0; i < 800 && (x != xE || y != yE); i++)
            {
                (x, y) = Mauerwinkel.Naechste(xA, yA, xE, yE, x, y);
                l.Add((x, y));
            }
            return l;
        }

        // ------------------------------------------------------------ Route
        private static int _okP, _okM, _okZeit;

        private static Linie Vorschau(int p, int xA, int yA, int xE, int yE, int m)
        {
            int jetzt = Environment.TickCount;
            if (_vorschau != null && _vorschau.Passt(p, xA, yA, xE, yE, m) && (uint)(jetzt - _vorschau.Zeit) < 400) return _vorschau;
            if (_okP != p || _okM != m || (uint)(jetzt - _okZeit) > 400) { _ok.Clear(); _okP = p; _okM = m; _okZeit = jetzt; }
            _vorschau = Berechne(p, xA, yA, xE, yE, m);
            _vorschau.Zeit = Environment.TickCount;
            return _vorschau;
        }

        private static readonly Dictionary<int, bool> _ok = new Dictionary<int, bool>();
        private static int _geprueft;

        // frei laut Spiel: billige Flag-Prüfung wie 0x7A596 ff., dann 0x7A3B0 mit nur dieser Kachel
        private static bool Frei(int p, int x, int y, int m)
        {
            if (!Da(x, y)) return false;
            int k = (y << 16) | x;
            if (_ok.TryGetValue(k, out bool ok)) return ok;
            if ((Fl(Kachel(x, y)) & 0x70300495) != 0) ok = false;
            else
            {
                _geprueft++;
                _pruefe(new IntPtr(_b + TM), p, x, y, x, y, m);
                ok = *(int*)(_b + TM + 0x204E6E4) == 0;
            }
            _ok[k] = ok;
            return ok;
        }

        private static bool Meiden(int x, int y, bool mauern)
        {
            int t = Kachel(x, y), f = Fl(t);
            if (mauern && (f & 0x100) != 0 && _b[SCHADEN + t] == 0) return true;
            if (_baeume.Value && (f & 0x3000) != 0) { int o = *(short*)(_b + OBJEKT + (long)t * 2); if (o > 0 && o < 4000) return true; }
            return false;
        }

        private static Linie Berechne(int p, int xA, int yA, int xE, int yE, int m)
        {
            var l = new Linie { P = p, XA = xA, YA = yA, XE = xE, YE = yE, M = m };
            if (!Da(xA, yA) || !Da(xE, yE) || (xA == xE && yA == yE)) return l;
            // 0x7A3B0 läuft evtl. gerade selbst (Schritt-Hook): seine Ergebnisfelder retten
            byte* tm = _b + TM;
            long s1 = *(long*)(tm + 0x204E6E4), s3 = *(long*)(tm + 0x204E810);
            int s0 = *(int*)(tm + 0x204E6EC), s2 = *(int*)(tm + 0x204E6FC), s4 = *(int*)(tm + 0x204E704);
            try
            {
                if (_nur && (m == 0x19 || m == 0x2E) && Beschaedigt(xA, yA, p))
                {
                    var nur = new List<(int x, int y)>();
                    foreach (var k in Gerade(xA, yA, xE, yE)) if (nur.Count == 0 || (k.x == xE && k.y == yE) || Beschaedigt(k.x, k.y, p)) nur.Add(k);
                    l.Weiter = Verketten(nur);
                    NurReparatur++;
                }
                else if (_fluss)
                {
                    _geprueft = 0;
                    var gerade = Gerade(xA, yA, xE, yE);
                    if (!Frei(p, xA, yA, m) || !Frei(p, xE, yE, m)) return l;
                    bool mauern = _mauern.Value, gut = true;
                    for (int i = 1; i < gerade.Count - 1 && gut; i++) gut = Frei(p, gerade[i].x, gerade[i].y, m) && !Meiden(gerade[i].x, gerade[i].y, mauern);
                    if (gut) { l.Weiter = Verketten(gerade); Routen++; return l; }
                    var weg = Suche(p, xA, yA, xE, yE, m, mauern);
                    if (weg == null && mauern) { _geprueft = 0; weg = Suche(p, xA, yA, xE, yE, m, false); }
                    if (weg == null) { OhneWeg++; return l; }
                    l.Weiter = Verketten(weg);
                    Routen++; Umwege++;
                }
            }
            finally
            {
                *(long*)(tm + 0x204E6E4) = s1; *(long*)(tm + 0x204E810) = s3;
                *(int*)(tm + 0x204E6EC) = s0; *(int*)(tm + 0x204E6FC) = s2; *(int*)(tm + 0x204E704) = s4;
            }
            return l;
        }

        private static Dictionary<int, int> Verketten(List<(int x, int y)> weg)
        {
            var d = new Dictionary<int, int>(weg.Count);
            for (int i = 0; i + 1 < weg.Count; i++) d[(weg[i].y << 16) | weg[i].x] = (weg[i + 1].y << 16) | weg[i + 1].x;
            return d;
        }

        private static readonly int[] DX = { 0, 1, 0, -1, 1, 1, -1, -1 }, DY = { -1, 0, 1, 0, -1, 1, 1, -1 };

        // A* (ganzzahlig, feste Reihenfolge → auf allen Rechnern gleich)
        private static List<(int x, int y)> Suche(int p, int xA, int yA, int xE, int yE, int m, bool mauern)
        {
            long gx = xE - xA, gy = yE - yA, lang = Math.Max(Math.Abs(gx), Math.Abs(gy));
            var kosten = new Dictionary<int, int>();
            var von = new Dictionary<int, int>();
            var zu = new HashSet<int>();
            var heap = new List<long>();
            int start = yA * 800 + xA, ziel = yE * 800 + xE;
            kosten[start] = 0;
            Push(heap, (long)Math.Max(Math.Abs(xE - xA), Math.Abs(yE - yA)) * 1000 << 20 | (uint)start);
            while (heap.Count > 0)
            {
                int k = (int)(Pop(heap) & 0xFFFFF);
                if (!zu.Add(k)) continue;
                if (k == ziel)
                {
                    var weg = new List<(int x, int y)>();
                    for (int q = k; ; q = von[q]) { weg.Add((q % 800, q / 800)); if (q == start) break; }
                    weg.Reverse();
                    return weg;
                }
                if (_geprueft > MAXPRUEF) return null;
                int x = k % 800, y = k / 800, g = kosten[k];
                for (int d = 0; d < 8; d++)
                {
                    int nx = x + DX[d], ny = y + DY[d], n = ny * 800 + nx;
                    if (!Da(nx, ny) || zu.Contains(n)) continue;
                    if (n != ziel && (!Frei(p, nx, ny, m) || Meiden(nx, ny, mauern))) continue;
                    long ab = Math.Abs((nx - xA) * gy - (ny - yA) * gx) / lang;   // Abstand zur Geraden in Kacheln
                    int neu = g + 1000 + (d >= 4 ? 1 : 0) + (int)Math.Min(ab, 60) * 4;
                    if (kosten.TryGetValue(n, out int alt) && alt <= neu) continue;
                    kosten[n] = neu; von[n] = k;
                    Push(heap, (long)(neu + Math.Max(Math.Abs(xE - nx), Math.Abs(yE - ny)) * 1000) << 20 | (uint)n);
                }
            }
            return null;
        }

        private static void Push(List<long> h, long v)
        {
            h.Add(v);
            int i = h.Count - 1;
            while (i > 0 && h[(i - 1) / 2] > h[i]) { (h[i], h[(i - 1) / 2]) = (h[(i - 1) / 2], h[i]); i = (i - 1) / 2; }
        }

        private static long Pop(List<long> h)
        {
            long v = h[0];
            h[0] = h[h.Count - 1];
            h.RemoveAt(h.Count - 1);
            for (int i = 0; ;)
            {
                int c = 2 * i + 1;
                if (c >= h.Count) break;
                if (c + 1 < h.Count && h[c + 1] < h[c]) c++;
                if (h[i] <= h[c]) break;
                (h[i], h[c]) = (h[c], h[i]);
                i = c;
            }
            return v;
        }
    }
}
