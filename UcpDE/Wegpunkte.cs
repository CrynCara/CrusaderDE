// o_shift_waypoints – Shift-Klick-Routen beginnen zuverlässig neu bzw. werden richtig verlängert.
// Idee wie UCP3 „Attack Move“ (Option „Shift-Klick-Wegpunkte korrigieren“; Monsterfish_), nur nach der Beschreibung, eigene Umsetzung.
// Befund DE (Eingabeverteiler 0x8C5F0, Shift-Klick 0x8FCE6): der Punktzähler 0x7CC6740 wird nur beim Auswählen (0x8C6F4) und beim
// Patrouille-Knopf (0x8BF37) auf 1 und beim normalen Laufbefehl (0x8FE64) auf 2 gesetzt. Endet eine Route (Trupp +0x582 = 0,
// +0x5DC = 0, 0x11ACCE), bleibt er stehen: Der nächste Shift-Klick hängt seinen Punkt per Chore 0x47 hinter die ALTEN Punkte und
// der Trupp läuft die alte Route noch einmal ab. Ab 10 Klicks wird nur noch Punkt 9 überschrieben.
// Eingriff: Hook 0x8FCF4 ruft Pruefen() vor der Entscheidung; es setzt nur den Zähler (reine Eingabe, Befehle gehen danach normal
// als Chore 0x11/0x47 hinaus – mehrspielersicher). Regeln (nur ohne scharfe Patrouille, 0x7CC673C = 0):
//   Route läuft (+0x582 = −1)                                   → Zähler = Punktzahl +0x5DE (anhängen, auch nach neuer Auswahl)
//   keine Route, Anführer läuft noch zum Ziel des Laufbefehls    → Zähler = 2 (Ziel bleibt erster Wegpunkt)
//   sonst                                                        → Zähler = 1 (neue Route)
// Kurz nach dem letzten Shift-Klick (Befehl noch nicht ausgeführt) bleibt der Zähler des Spiels unangetastet.
using System;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class Wegpunkte
    {
        internal static int Neu, Verlaengert, Angehaengt;
        private const long TRUPP = 0x7CC6720, EIN = 0x67E8400, PATROUILLE = 0x7CC673C, ZAEHLER = 0x7CC6740;
        private const int FRIST = 700;   // ms: solange kann der vorige Klick noch unterwegs sein
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void PruefFn();
        private static PruefFn _fn;
        private static byte* _b;
        private static int _letzterKlick = Environment.TickCount - 10000, _letzterTrupp;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, long fnZelle)
        {
            _b = (byte*)basis;
            _fn = Pruefen;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
        }

        private static void Pruefen()
        {
            try
            {
                int t = *(int*)(_b + TRUPP);
                if (t <= 0 || t >= 0x1194 || *(int*)(_b + PATROUILLE) != 0) return;
                int jetzt = Environment.TickCount, zaehler = *(int*)(_b + ZAEHLER);
                byte* tr = _b + TRUPP + (long)t * 0x688;
                int uid = *(int*)(tr + 0x34);
                bool frisch = uid == _letzterTrupp && unchecked(jetzt - _letzterKlick) < FRIST && zaehler > 1;
                _letzterKlick = jetzt; _letzterTrupp = uid;
                if (frisch) return;
                *(int*)(_b + ZAEHLER) = Bestimmen(t);
            }
            catch (Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_shift_waypoints] " + e); } }
        }

        // Zählerstand, den der Shift-Klick vorfinden soll
        internal static int Bestimmen(int t)
        {
            byte* tr = _b + TRUPP + (long)t * 0x688;
            int punkte = *(short*)(tr + 0x5DE);
            if (*(short*)(tr + 0x582) == -1 && punkte >= 2 && punkte <= 10) { Verlaengert++; return punkte; }
            int anf = *(short*)(tr + 0x5A);
            if (*(short*)(tr + 0x582) == 0 && *(short*)(tr + 0x5DC) == 1 && punkte == 2 && anf > 0 && anf < 0x4000)
            {
                byte* a = _b + EIN + (long)anf * 0x490;
                int px = *(short*)(tr + 0x5B8), py = *(short*)(tr + 0x5BA);
                int weg = Math.Max(Math.Abs(*(short*)(a + 0x71C) - px), Math.Abs(*(short*)(a + 0x71E) - py));
                int ziel = Math.Max(Math.Abs(*(short*)(a + 0x744) - px), Math.Abs(*(short*)(a + 0x746) - py));
                if (*(short*)(a + 0x918) == 0x65 && ziel <= 8 && weg > 3) { Angehaengt++; return 2; }
            }
            Neu++;
            return 1;
        }
    }
}
