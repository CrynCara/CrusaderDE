// o_tunneler_unpickable – grabende Tunnelgräber lassen sich nicht anwählen und bekommen keine Gruppenbefehle.
// Idee wie UCP3 „Improved Tunnelers“ („Diggers are left alone“, Teil Auswahl), eigene Umsetzung nach der Beschreibung:
// Ein Tunnelgräber eines menschlichen Spielers in Zustand 8 (Eingang graben) oder 109 mit +0x987 > 0 (Abtauchen) wird – wie das Spiel
// es beim Einsteigen von Ingenieuren macht (0x15F440) – einmal aus seinem Trupp genommen (0x19A5D0) und, solange er gräbt, in jedem
// Takt abgewählt (0x186C20). Unter der Erde (+0x6EC = 1) lässt ihn schon das Original in Ruhe.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class Graeberauswahl
    {
        internal static int Abgewaehlt, AusTrupp;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void AbwahlFn(IntPtr einheiten, int u);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TruppFn(IntPtr einheiten, int spieler, int u, int null0);
        private static byte* _b;
        private static AbwahlFn _abwahl;
        private static TruppFn _ausTrupp;
        private static readonly HashSet<int> _frei = new HashSet<int>();   // UIDs, die schon aus dem Trupp sind
        private static bool _fehler;
        private static int _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis)
        {
            _b = (byte*)basis;
            _abwahl = (AbwahlFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x186C20), typeof(AbwahlFn));
            _ausTrupp = (TruppFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x19A5D0), typeof(TruppFn));
            SimTakt.Anmelden("graeberauswahl", Takt, "o_tunneler_unpickable");
        }

        private static short S(byte* p, int o) => *(short*)(p + o);

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt) _frei.Clear();
                _letzterTakt = takt;
                byte* ein = _b + 0x67E8400;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (S(e, 0x6E6) != 5 || S(e, 0x6E4) != 2) continue;
                    short z = S(e, 0x918);
                    if (z != 8 && !(z == 109 && *(sbyte*)(e + 0x987) > 0)) continue;
                    int p = S(e, 0x6EE);
                    if (p < 1 || p > 8 || *(int*)(_b + 0x8574C44 + p * 4) > 0) continue;   // KI-Trupps verwaltet das Spiel
                    if (S(e, 0x68C) != 0) { _abwahl(new IntPtr(ein), i); Abgewaehlt++; }
                    if (S(e, 0x930) > 0 && _frei.Add(*(int*)(e + 0x6F0))) { _ausTrupp(new IntPtr(ein), p, i, 0); AusTrupp++; }
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tunneler_unpickable] " + ex); }
            }
        }
    }
}
