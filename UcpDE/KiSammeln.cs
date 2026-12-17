// ai_rally_distance – das KI-Heer sammelt sich auch außer Reichweite bemannter Mauern und Türme der Zielburg.
// Eigener Nachbau von aic-tactics DefenceDistances beim Sammelplatz (nur Anleitung gelesen), daten\261210_RE_Lager_Mauersturm_Sammeln.md (3b).
// Vanilla 0x2D250 misst 50/70/98 Kacheln nur ab dem begehbaren Burginneren; vorgeschobene Mauern zählen nicht. Aufruf 0x3BDD2 → Sammeln:
// nach dem Original werden bemannte Befestigungen, deren Schützen mehr als ein Viertel der eigenen Fernkämpfer wert sind, zusätzliche
// Startpunkte (Byte 0x535EF90 = 1) und 0xD9190 misst neu. Bleibt kein Platz übrig, gilt wieder Vanilla.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class KiSammeln
    {
        internal static int Aufrufe, Verlegt, OhnePlatz, Sicher;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void MessFn(IntPtr ki, int spieler, int mitRadius);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FlutFn(IntPtr pf, int weite, int radius, int gebiet, int spieler);
        private static MessFn _fn, _original; private static FlutFn _flut;
        private static int _takt;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, long zelle)
        {
            KiBurgring.Starten(basis);
            KiTaktik.Standard("DefenceDistances", true, "ai_rally_distance: also keep distance from manned walls and towers.");
            _original = (MessFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x2D250), typeof(MessFn));
            _flut = (FlutFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0xD9190), typeof(FlutFn));
            SimTakt.Anmelden("kisammeln", t => { _takt = t; KiTaktik.Takt(t); }, "ai_rally_distance");
            _fn = Sammeln;
            *(long*)zelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
        }

        private static void Sammeln(IntPtr ki, int p, int mitRadius)
        {
            _original(ki, p, mitRadius);
            try
            {
                Aufrufe++;
                if (p < 1 || p > 8 || !KiTaktik.Schalter(p, "DefenceDistances")) return;
                byte* s = KiBurgring.Spieler(p);
                int z = *(int*)(s + 0x2BD8);
                if (!KiBurgring.IstFeind(p, z)) return;
                var burg = KiBurgring.Lesen(z, _takt);
                if (burg == null || burg.Schuetzen.Count == 0) return;
                int eigen = 0;
                for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
                {
                    byte* e = KiBurgring.Einheit(i);
                    int rolle = *(short*)(e + 0xA82);
                    if (KiTrupps.Lebt(i, p) && rolle >= 11 && rolle <= 20 && KiBurgring.Fern(*(short*)(e + 0x6E6))) eigen += KiBurgring.Kampfwert(*(short*)(e + 0x6E6));
                }
                var kacheln = new List<int>(); var gefahr = new List<(int X, int Y)>();
                foreach (var grp in Gruppen(burg.Schuetzen))
                {
                    int wert = 0;
                    foreach (var k in grp) wert += k.Wert;
                    if (wert * 4 <= eigen) continue;
                    foreach (var k in grp) { int t = KiBurgring.Kachel(k.X, k.Y); if (t > 0) { kacheln.Add(t); gefahr.Add((k.X, k.Y)); } }
                }
                if (kacheln.Count == 0) return;
                // liegt der Platz des Spiels schon außer Schussweite, bleibt er (sonst wanderte jeder Sammelplatz unnötig weit zurück)
                if (Platz(s, out int sx, out int sy) && gefahr.TrueForAll(k => Math.Max(Math.Abs(k.X - sx), Math.Abs(k.Y - sy)) > KiBurgring.SchussWeite)) { Sicher++; return; }
                int weite = *(int*)(KiBurgring.Spieler(z) + 0x3998), radius = weite > 120 ? 98 : weite > 90 ? 70 : 50;
                int bergfried = *(int*)(s + 0x1E0);
                if (bergfried <= 0) return;
                int* anzahl = (int*)(KiBurgring.B + 0x405B4F0);
                foreach (int t in kacheln) KiBurgring.B[0x535EF90 + t] = 1;
                *anzahl = 0;
                _flut(new IntPtr(KiBurgring.B + 0x60AD660), 110, radius, *(short*)(KiBurgring.B + 0x50EC690 + (long)bergfried * 2), p);
                if (*anzahl > 0) { Verlegt++; return; }
                OhnePlatz++;
                *anzahl = 0;
                _original(ki, p, mitRadius);
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_rally_distance] " + ex); } }
        }

        // der Platz, den 0x3BD50 gleich aus der Kandidatenliste nimmt: kleinster Abstand zum eigenen Bergfried + Byte 0x53FB9D0
        private static bool Platz(byte* s, out int px, out int py)
        {
            px = py = 0;
            int n = Math.Min(*(int*)(KiBurgring.B + 0x405B4F0), 1000), best = int.MaxValue, bx = *(int*)(s + 0x1D8), by = *(int*)(s + 0x1DC);
            for (int i = 0; i < n; i++)
            {
                int t = *(int*)(KiBurgring.B + 0x405B4F4 + i * 8);
                if (t <= 0 || t >= 0x4E520) continue;
                int y = *(short*)(KiBurgring.B + 0x3AAE2A4 + (long)t * 2);
                if (y < 0 || y >= 800) continue;
                int x = t - *(int*)(KiBurgring.B + 0x402FF2C + y * 12), w = Math.Max(Math.Abs(x - bx), Math.Abs(y - by)) + KiBurgring.B[0x53FB9D0 + t];
                if (w < best) { best = w; px = x; py = y; }
            }
            return best < int.MaxValue;
        }

        // Schützen, die höchstens 3 Kacheln auseinander stehen, bilden eine Gruppe
        private static List<List<(int X, int Y, int Wert)>> Gruppen(List<(int X, int Y, int Wert)> alle)
        {
            var offen = new List<(int X, int Y, int Wert)>(alle);
            var erg = new List<List<(int X, int Y, int Wert)>>();
            while (offen.Count > 0)
            {
                var g = new List<(int X, int Y, int Wert)> { offen[0] };
                offen.RemoveAt(0);
                for (int k = 0; k < g.Count; k++)
                    for (int m = offen.Count - 1; m >= 0; m--)
                        if (Math.Max(Math.Abs(offen[m].X - g[k].X), Math.Abs(offen[m].Y - g[k].Y)) <= 3) { g.Add(offen[m]); offen.RemoveAt(m); }
                erg.Add(g);
            }
            return erg;
        }
    }
}
