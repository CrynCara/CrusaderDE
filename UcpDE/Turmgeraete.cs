// ai_towerengines – die KI nutzt bis zu 10 Standplätze je Verteidigungsgerät (Mangonel, Balliste, Tribok, Feuerballiste) statt 5.
// Vanilla: 0x29B40 nimmt höchstens 5 Plätze je Art; Gerätezustände PB+0x368C = 4 Arten × 5 × 5 int. Bis 0.21.1 wurde nur die Grenze entfernt –
// ab Platz 5 lief jede Art in die Zustände der nächsten, die 6. Feuerballiste in fremde KI-Werte (daten\261211_RE_Mehr_Standplaetze.md, 3.3).
// Jetzt: 0x29B40 (Aufruf 0x2AEE4) und 0x40DB0 (Zelt fertig; Aufrufe 0xA678D, 0xA95AC) laufen zweimal: für die Plätze 0–4 mit den Zuständen des
// Spiels, dann für 5–9 mit eigenen; dazu werden Plätze, Anzahl und Zustände kurz getauscht. Eigene Zustände liegen im Spielstand.
// Fehlt dort der Eintrag (alter Spielstand), werden vorhandene Geräte am Platz übernommen, damit die KI sie nicht doppelt baut.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class Turmgeraete
    {
        internal static int Zweite, Uebernommen, Fremd;   // Zähler für die Abnahme; Fremd = Werte hinter der Zustandstabelle verändert (Soll 0)
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BauFn(IntPtr ki, int spieler);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ZeltFn(IntPtr ki, int spieler, int gebaeude, int einheit);
        private static BauFn _bau, _bauOriginal;
        private static ZeltFn _zelt, _zeltOriginal;
        private const int ZUSTAND = 0x368C, PLATZ = 0x39DC, ANZAHL = 0x3E8C, Werte = 100;   // 4 Arten × 5 Plätze × (Einheit, UID, Zähler, frei, Gebäude)
        private static readonly int[] Typ = { 41, 61, 40, 77 };   // Reihen 2–5
        private static readonly int[][] _eigen = new int[9][];
        private static readonly bool[] _suchen = new bool[9];
        private static readonly object _sperre = new object();
        private static bool _fehler;

        // in Awake
        internal static void Anmelden() => Spielstand.Anmelden("ai_towerengines", "xcara.ucpde.turmgeraete", false, new[] { "zustaende" }, Sichern, Laden);

        internal static void Starten(IntPtr basis, long bauZelle, long zeltZelle)
        {
            KiBurgring.Starten(basis);
            _bauOriginal = (BauFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x29B40), typeof(BauFn));
            _zeltOriginal = (ZeltFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x40DB0), typeof(ZeltFn));
            _bau = Bau; _zelt = Zelt;
            *(long*)bauZelle = Marshal.GetFunctionPointerForDelegate(_bau).ToInt64();
            *(long*)zeltZelle = Marshal.GetFunctionPointerForDelegate(_zelt).ToInt64();
        }

        private static void Bau(IntPtr ki, int p) => Doppelt(p, () => _bauOriginal(ki, p));
        private static void Zelt(IntPtr ki, int p, int gebaeude, int einheit) => Doppelt(p, () => _zeltOriginal(ki, p, gebaeude, einheit));

        private static int* Anzahl(int p, int art) => (int*)(KiBurgring.Spieler(p) + ANZAHL + (art + 2) * 4);
        private static int* Plaetze(int p, int art) => (int*)(KiBurgring.Spieler(p) + PLATZ + (art + 2) * 40);

        private static void Doppelt(int p, Action original)
        {
            bool mehr = false;
            if (p >= 1 && p <= 8) for (int a = 0; a < 4; a++) if (*Anzahl(p, a) > 5) mehr = true;
            if (!mehr) { original(); return; }
            lock (_sperre)
            {
                var anzahl = new int[4];
                for (int a = 0; a < 4; a++) { anzahl[a] = *Anzahl(p, a); *Anzahl(p, a) = Math.Min(5, anzahl[a]); }
                byte* s = KiBurgring.Spieler(p);
                int* f = (int*)(s + ZUSTAND + Werte * 4);
                var vor = new int[25];
                for (int i = 0; i < 25; i++) vor[i] = f[i];
                try { original(); }
                finally { for (int a = 0; a < 4; a++) *Anzahl(p, a) = anzahl[a]; }
                var eigen = _eigen[p] ?? (_eigen[p] = new int[Werte]);
                if (_suchen[p]) { _suchen[p] = false; try { Uebernehmen(p, eigen); } catch (Exception e) { Melden(e); } }
                Tauschen(p, eigen, anzahl, true);
                try { original(); Zweite++; }
                finally { Tauschen(p, eigen, anzahl, false); }
                for (int i = 0; i < 25; i++) if (vor[i] != f[i]) Fremd++;
            }
        }

        private static void Tauschen(int p, int[] eigen, int[] anzahl, bool hin)
        {
            int* z = (int*)(KiBurgring.Spieler(p) + ZUSTAND);
            for (int i = 0; i < Werte; i++) { int t = z[i]; z[i] = eigen[i]; eigen[i] = t; }
            for (int a = 0; a < 4; a++)
            {
                int* pl = Plaetze(p, a);
                for (int k = 0; k < 5; k++) { int t = pl[k]; pl[k] = pl[k + 5]; pl[k + 5] = t; }
                *Anzahl(p, a) = hin ? Math.Max(0, Math.Min(5, anzahl[a] - 5)) : anzahl[a];
            }
        }

        // Spielstand ohne unseren Eintrag: lebende Geräte, die (bis 3 Kacheln) am Platz stehen und noch nirgends eingetragen sind
        private static void Uebernehmen(int p, int[] eigen)
        {
            int* z = (int*)(KiBurgring.Spieler(p) + ZUSTAND);
            var belegt = new HashSet<int>();
            for (int i = 0; i < Werte; i += 5) { belegt.Add(z[i]); belegt.Add(eigen[i]); }
            for (int a = 0; a < 4; a++)
                for (int k = 5; k < Math.Min(10, *Anzahl(p, a)); k++)
                {
                    int s = (a * 5 + k - 5) * 5, t = Plaetze(p, a)[k];
                    if (t <= 0 || t >= 0x4E520 || eigen[s] != 0 || eigen[s + 4] != 0) continue;
                    int y = *(short*)(KiBurgring.B + 0x3AAE2A4 + (long)t * 2);
                    if (y < 0 || y >= 800) continue;
                    int x = t - *(int*)(KiBurgring.B + 0x402FF2C + y * 12);
                    for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
                    {
                        byte* e = KiBurgring.Einheit(i);
                        if (*(short*)(e + 0x6E6) != Typ[a] || *(short*)(e + 0x6EE) != p || *(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x8F8) != 0 || belegt.Contains(i)) continue;
                        if (Math.Max(Math.Abs(*(short*)(e + 0x71C) - x), Math.Abs(*(short*)(e + 0x71E) - y)) > 3) continue;
                        eigen[s] = i; eigen[s + 1] = *(int*)(e + 0x6F0); belegt.Add(i); Uebernommen++;
                        break;
                    }
                }
        }

        private static Dictionary<string, string> Sichern(bool karte, string datei)
        {
            if (karte) return null;
            lock (_sperre)
                return new Dictionary<string, string> { ["zustaende"] = string.Join("\n", Enumerable.Range(1, 8).Where(p => _eigen[p] != null).Select(p => p + ":" + string.Join(",", _eigen[p]))) };
        }

        private static void Laden(Dictionary<string, string> d)
        {
            lock (_sperre)
            {
                bool da = d.TryGetValue("zustaende", out string t);
                for (int p = 1; p <= 8; p++) { _eigen[p] = null; _suchen[p] = !da; }
                if (!da) return;
                foreach (string zeile in t.Split('\n'))
                {
                    int k = zeile.IndexOf(':');
                    if (k < 1 || !int.TryParse(zeile.Substring(0, k), out int p) || p < 1 || p > 8) continue;
                    var w = zeile.Substring(k + 1).Split(',').Select(x => int.TryParse(x, out int n) ? n : 0).ToArray();
                    if (w.Length == Werte) _eigen[p] = w;
                }
            }
        }

        private static void Melden(Exception e) { if (_fehler) return; _fehler = true; Plugin.Log.LogError("[ai_towerengines] " + e); }
    }
}
