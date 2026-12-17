// ai_siege_tent_retry – scheitert im Angriff ein Belagerungszelt, bekommt der Bautrupp einen neuen Platz (bis zu dreimal).
// Eigener Nachbau nach aic-tactics SafeSiegePlacement (nur Anleitung gelesen).
// Vanilla 0x2B080 ruft je Gerät 0x1134D0: die Platzsuche 0xEA760 nimmt nur Kacheln GENAU im Abstand 60 der Entfernungskarte der Zielburg
// (0x5759230); findet sie keine oder lehnt 0x6D580 ab (Fehlermerker 0x60AD4AC), stehen die Ingenieure ohne Zelt herum. Hook 0x2B275: nach
// einem Fehlschlag meldet sich Gescheitert(Trupp, Kennung, Spieler). Im Simulationstakt sucht Suchen() selbst einen Platz und baut wie 0x1134D0:
// 0x6D580, dann Gebäude +0x308 = Trupp +0x610, +0x334 = 2 und der Truppbefehl 0xF (0x11E960).
// Die Prüfung eines Platzes folgt dem bewährten xCara_RaidTentSpawningFixDE (SpotSearch.Check): 3×3 Kacheln auf der Karte, gesperrte
// Geländeflags, kein Gebäude/Objekt, keine Einheit, Abstand zu fremden Einheiten, abgelehnte Plätze eine Zeit lang gesperrt.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Zeltversuch
    {
        internal static int Gemeldet, Gebaut, Abgelehnt, OhnePlatz, Aufgegeben;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void MeldeFn(int trupp, int kennung, int spieler);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BauFn(IntPtr karte, int spieler, int x, int y, int kennung, int drei, int art, int null8);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BefehlFn(IntPtr trupps, int trupp, int befehl, int gebaeude, int id, int null6);
        private static MeldeFn _fn; private static BauFn _bau; private static BefehlFn _befehl;
        private sealed class Fall { public int Trupp, Uid, Kennung, Spieler, Versuche, Naechster; }
        private static readonly List<Fall> _faelle = new List<Fall>();
        private static readonly Dictionary<int, int> _gesperrt = new Dictionary<int, int>();   // x << 16 | y → bis Takt
        private static ConfigEntry<int> _feind;
        private static ConfigEntry<bool> _log;
        private static int _takt;
        private static bool _fehler;
        private static int _zeilen;

        // Geländeflags: die Sperrmaske der Platzsuche 0xEA760 (0x4A7014B1, 0x4) und die des Raubzelt-Fixes zusammen
        private const uint Maske = 0x4A7014B1u | 0x1u | 0x4u | 0x30u | 0x100u | 0x400u | 0x3000u | 0x100000u | 0x200000u | 0xF000000u | 0x10000000u | 0x20000000u | 0x40000000u;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            KiBurgring.Starten(basis);
            _bau = (BauFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x6D580), typeof(BauFn));
            _befehl = (BefehlFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x11E960), typeof(BefehlFn));
            _feind = cfg.Bind("SiegeTents", "RetryEnemyDistance", 8, new ConfigDescription("ai_siege_tent_retry: minimum distance (tiles) of a new tent spot from enemy units.", new AcceptableValueRange<int>(0, 40)));
            _log = cfg.Bind("SiegeTents", "RetryLog", true, "ai_siege_tent_retry: write new tent spots to the log (max 200 lines).");
            SimTakt.Anmelden("zeltversuch", Takt, "ai_siege_tent_retry");
            _fn = Gescheitert;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
        }

        private static void L(string s) { if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo("[ai_siege_tent_retry] " + s); }

        internal static void Gescheitert(int trupp, int kennung, int spieler)
        {
            if (trupp <= 0 || trupp >= 0x2800 || spieler < 1 || spieler > 8) return;
            Gemeldet++;
            _faelle.Add(new Fall { Trupp = trupp, Uid = *(int*)(KiBurgring.Trupp(trupp) + 0x34), Kennung = kennung, Spieler = spieler, Naechster = _takt + 20 });
        }

        private static void Takt(int takt)
        {
            if (takt < _takt) { _faelle.Clear(); _gesperrt.Clear(); }
            _takt = takt;
            if (_faelle.Count == 0 || takt % 10 != 4) return;
            try
            {
                for (int k = _faelle.Count - 1; k >= 0; k--)
                {
                    var f = _faelle[k];
                    if (takt < f.Naechster) continue;
                    byte* tr = KiBurgring.Trupp(f.Trupp);
                    int z = *(int*)(KiBurgring.Spieler(f.Spieler) + 0x2BA4), a = KiBurgring.Anfuehrer(f.Trupp);
                    // Trupp aufgelöst, schon anderweitig beschäftigt oder der Angriff ist vorbei
                    if (*(int*)(tr + 0x34) != f.Uid || *(short*)(tr + 0x50) != 0x410 || a == 0 || z < 3 || z > 5) { _faelle.RemoveAt(k); continue; }
                    f.Versuche++; f.Naechster = takt + 100;
                    if (Bauen(f, a)) { _faelle.RemoveAt(k); continue; }
                    if (f.Versuche >= 3) { Aufgegeben++; _faelle.RemoveAt(k); L($"player {f.Spieler}: no tent spot after 3 attempts (id {f.Kennung})."); }
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_siege_tent_retry] " + ex); } }
        }

        private static bool Bauen(Fall f, int anf)
        {
            if (!Suchen(f.Spieler, anf, out int x, out int y)) { OhnePlatz++; return false; }
            _gesperrt[(x << 16) | y] = _takt + 3000;
            byte* tr = KiBurgring.Trupp(f.Trupp);
            _bau(new IntPtr(KiBurgring.B + 0x405EDB0), *(int*)(tr + 0x2C), x - 1, y - 1, f.Kennung, 3, 0xF, 0);
            int flag = *(int*)(KiBurgring.B + 0x60AD4AC);
            if (flag != 0) { Abgelehnt++; L($"player {f.Spieler}: spot {x},{y} rejected (flag {flag}, reason 0x{*(int*)(KiBurgring.B + 0x60AD4B4):X})."); return false; }
            int n = *(int*)(KiBurgring.B + 0x60AD3F8);
            byte* g = KiBurgring.B + KiBurgring.GEB + (long)n * 0x32C;
            int typ = n > 0 ? *(short*)(g + 0x12E) : 0;
            if (n <= 0 || *(short*)(g + 0x132) != *(int*)(tr + 0x2C) || !(typ == 54 || (typ >= 80 && typ <= 84))) { Abgelehnt++; return false; }
            *(int*)(g + 0x308) = *(short*)(tr + 0x610);
            *(short*)(g + 0x334) = 2;
            _befehl(new IntPtr(KiBurgring.B + KiBurgring.TRUPP), f.Trupp, 0xF, n, *(int*)(g + 0x134), 0);
            Gebaut++;
            L($"player {f.Spieler}: tent (type {typ}) attempt {f.Versuche} at {x},{y}.");
            return true;
        }

        // nächster brauchbarer Platz zum Anführer; bevorzugt im üblichen Abstand (Entfernungskarte 45–90, Vanilla genau 60) zur Zielburg
        private static bool Suchen(int p, int anf, out int bx, out int by)
        {
            bx = by = 0;
            byte* e = KiBurgring.Einheit(anf);
            int ax = *(short*)(e + 0x71C), ay = *(short*)(e + 0x71E), z = *(int*)(KiBurgring.Spieler(p) + 0x2BD8);
            if (z < 1 || z > 8) return false;
            var feinde = new List<(int X, int Y)>();
            int dist = _feind.Value;
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n && dist > 0; i++)
            {
                byte* u = KiBurgring.Einheit(i);
                if (*(short*)(u + 0x6E4) != 2 || !KiBurgring.IstFeind(p, *(short*)(u + 0x6EE))) continue;
                int ux = *(short*)(u + 0x71C), uy = *(short*)(u + 0x71E);
                if (Math.Max(Math.Abs(ux - ax), Math.Abs(uy - ay)) <= 70 + dist) feinde.Add((ux, uy));
            }
            var kand = new List<(int Kosten, int X, int Y)>();
            for (int y = Math.Max(2, ay - 60); y <= Math.Min(797, ay + 60); y++)
                for (int x = Math.Max(2, ax - 60); x <= Math.Min(797, ax + 60); x++)
                {
                    int t = KiBurgring.Kachel(x, y);
                    if (t == 0) continue;
                    int d = *(short*)(KiBurgring.B + 0x5759230 + ((long)z * 0x4E520 + t) * 2);
                    if (d < 45 || d > 90) continue;
                    kand.Add((Math.Max(Math.Abs(x - ax), Math.Abs(y - ay)) + Math.Abs(d - 60) * 2, x, y));
                }
            kand.Sort((a, b) => a.Kosten.CompareTo(b.Kosten));
            Flut(ax, ay);
            foreach (var k in kand)
            {
                if (_gesperrt.TryGetValue((k.X << 16) | k.Y, out int bis) && bis > _takt) continue;
                if (!Platz(k.X, k.Y)) continue;
                bool nah = false;
                foreach (var f in feinde) { int dx = f.X - k.X, dy = f.Y - k.Y; if (dx * dx + dy * dy < dist * dist) { nah = true; break; } }
                if (nah || Gesperrt(k.X, k.Y) || !Draussen(k.X, k.Y)) continue;
                bx = k.X; by = k.Y;
                return true;
            }
            return false;
        }

        // schon ein abgelehnter/benutzter Platz im Umkreis von 2 Kacheln?
        private static bool Gesperrt(int x, int y)
        {
            foreach (var g in _gesperrt) if (g.Value > _takt && Math.Abs((g.Key >> 16) - x) <= 2 && Math.Abs((g.Key & 0xFFFF) - y) <= 2) return true;
            return false;
        }

        // Flutung vom Anführer aus über Kacheln ohne Mauer (0x100) und Gebäude (0x400), also nicht durch Tore: was sie erreicht, liegt auf
        // derselben Seite der Mauern wie der Bautrupp – die Geräte kommen von dort auch weg. Gegenstück zu „Outside“ im Raubzelt-Fix;
        // die Spielprüfung 0xE2610 reicht nicht, denn sie führt auch durch eigene und verbündete Tore in deren Burghof.
        private const int Halb = 62;
        private static readonly bool[] _draussen = new bool[(2 * Halb + 1) * (2 * Halb + 1)];
        private static int _fx, _fy;
        private static void Flut(int ax, int ay)
        {
            Array.Clear(_draussen, 0, _draussen.Length);
            _fx = ax - Halb; _fy = ay - Halb;
            var q = new Queue<int>();
            Saat(Halb, Halb, q);
            while (q.Count > 0)
            {
                int k = q.Dequeue(), lx = k % (2 * Halb + 1), ly = k / (2 * Halb + 1);
                Saat(lx + 1, ly, q); Saat(lx - 1, ly, q); Saat(lx, ly + 1, q); Saat(lx, ly - 1, q);
            }
        }
        private static void Saat(int lx, int ly, Queue<int> q)
        {
            if (lx < 0 || ly < 0 || lx > 2 * Halb || ly > 2 * Halb) return;
            int k = ly * (2 * Halb + 1) + lx;
            if (_draussen[k]) return;
            int t = KiBurgring.Kachel(_fx + lx, _fy + ly);
            if (t == 0) return;
            if ((*(uint*)(KiBurgring.B + 0x48F71B0 + (long)t * 4) & 0x500) != 0 || *(short*)(KiBurgring.B + 0x4B6AA50 + (long)t * 2) != 0) return;
            if (*(short*)(KiBurgring.B + 0x50EC690 + (long)t * 2) == 0) return;   // kein begehbares Gebiet (Wasser, Fels)
            _draussen[k] = true; q.Enqueue(k);
        }
        private static bool Draussen(int x, int y)
        {
            int lx = x - _fx, ly = y - _fy;
            return lx >= 0 && ly >= 0 && lx <= 2 * Halb && ly <= 2 * Halb && _draussen[ly * (2 * Halb + 1) + lx];
        }

        // 3×3 Kacheln um (x, y): auf der Karte, Gelände frei, kein Gebäude/Objekt, keine Einheit
        private static bool Platz(int x, int y)
        {
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                {
                    int t = KiBurgring.Kachel(x + ox, y + oy);
                    if (t == 0) return false;
                    if ((*(uint*)(KiBurgring.B + 0x48F71B0 + (long)t * 4) & Maske) != 0) return false;
                    if (*(short*)(KiBurgring.B + 0x4ACE010 + (long)t * 2) != 0 || *(short*)(KiBurgring.B + 0x4B6AA50 + (long)t * 2) != 0) return false;
                    if (*(short*)(KiBurgring.B + 0x4C559B0 + (long)t * 2) != 0) return false;
                }
            return true;
        }
    }
}
