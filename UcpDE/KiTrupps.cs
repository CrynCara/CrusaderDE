// Abgezweigte KI-Trupps (Zusatzpatrouillen, Zusatzwachen, Raubteilung, Verbündetenhilfe, Lordjagd): eigener Trupp außerhalb der KI-Slots.
// Das Spiel befehligt nur Trupps in seinen Slots, darum gehorchen abgezweigte Einheiten allein uns; die Rolle (+0xA82) behalten sie, sie zählen
// also weiter zum Heer. Zurück: aus dem Trupp nehmen (SE UnassignUnit) und vom Spiel in die Rolle einteilen lassen (0x294B0, Raub 0x292F0).
// Höchstens 8 Trupps je KI. Nach dem Laden eines Spielstands kennt das Plugin seine Trupps nicht mehr: verwaiste Einheiten mit Angriffsrolle
// (Trupp in keinem Slot) werden beim ersten Takt wieder eingeteilt.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SHCDESE.API;

namespace UcpDE
{
    internal static unsafe class KiTrupps
    {
        internal static int Gebildet, Aufgeloest, Eingesammelt;
        internal sealed class Abteilung
        {
            public int Spieler, Trupp, Nr;
            public uint Uid;
            public string Zweck;
            public int Befehl = int.MinValue, A, B, C;   // frei für den Besitzer
            public readonly List<int> Leute = new List<int>();
        }
        internal static readonly List<Abteilung> Alle = new List<Abteilung>();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RolleFn(IntPtr ki, int einheit, int rolle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RaubFn(IntPtr ki, int einheit);
        private static RolleFn _rolle; private static RaubFn _raub;
        private static int _letzter = -1;
        private static bool _fehler;

        internal static void Starten(IntPtr basis)
        {
            KiBurgring.Starten(basis);
            if (_rolle != null) return;
            _rolle = (RolleFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x294B0), typeof(RolleFn));
            _raub = (RaubFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x292F0), typeof(RaubFn));
            SimTakt.Anmelden("kitrupps", Takt, "KiTrupps");
        }

        internal static bool Lebt(int i, int p) { byte* e = KiBurgring.Einheit(i); return *(short*)(e + 0x6E4) == 2 && *(short*)(e + 0x8F8) == 0 && *(short*)(e + 0x6EE) == p; }
        internal static int Anzahl(int p) { int n = 0; foreach (var a in Alle) if (a.Spieler == p) n++; return n; }
        internal static List<Abteilung> Von(int p, string zweck) => Alle.FindAll(a => a.Spieler == p && a.Zweck == zweck);

        // lebende Mitglieder eines Trupps
        internal static List<int> Mitglieder(int p, int trupp)
        {
            var l = new List<int>();
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
                if (*(short*)(KiBurgring.Einheit(i) + 0x930) == trupp && Lebt(i, p)) l.Add(i);
            return l;
        }

        internal static Abteilung Abzweigen(int p, List<int> leute, string zweck, int nr)
        {
            if (leute.Count == 0 || Anzahl(p) >= 8) return null;
            var api = GameTribeManagerAPI.Instance;
            int t = (int)api.Create(p);
            if (t <= 0 || t >= 0x2800) return null;
            var a = new Abteilung { Spieler = p, Trupp = t, Zweck = zweck, Nr = nr, Uid = (uint)*(int*)(KiBurgring.Trupp(t) + 0x34) };
            Aufnehmen(a, leute);
            if (a.Leute.Count == 0) return null;
            Alle.Add(a); Gebildet++;
            return a;
        }

        internal static void Aufnehmen(Abteilung a, List<int> leute)
        {
            var api = GameTribeManagerAPI.Instance;
            foreach (int i in leute)
            {
                if (!Lebt(i, a.Spieler)) continue;
                int alt = *(short*)(KiBurgring.Einheit(i) + 0x930);
                if (alt == a.Trupp) continue;
                if (alt > 0) api.UnassignUnit(alt, i);
                if (api.AssignUnit(a.Trupp, i)) a.Leute.Add(i);
            }
        }

        internal static void Entlassen(Abteilung a)
        {
            Alle.Remove(a); Aufgeloest++;
            foreach (int i in a.Leute) if (Lebt(i, a.Spieler) && *(short*)(KiBurgring.Einheit(i) + 0x930) == a.Trupp) Einteilen(i, a.Trupp);
        }
        internal static void EntlasseAlle(int p, string zweck) { foreach (var a in Von(p, zweck)) Entlassen(a); }

        // eine Einheit verlässt die Abteilung und geht in ihre KI-Rolle zurück
        internal static void Zurueck(Abteilung a, int i) { a.Leute.Remove(i); if (Lebt(i, a.Spieler)) Einteilen(i, a.Trupp); }

        private static void Einteilen(int i, int trupp)
        {
            int rolle = *(short*)(KiBurgring.Einheit(i) + 0xA82);
            GameTribeManagerAPI.Instance.UnassignUnit(trupp, i);
            var ki = new IntPtr(KiBurgring.B + 0x404C950);
            if (rolle == 2) _raub(ki, i); else if (rolle >= 10 && rolle <= 20) _rolle(ki, i, rolle);
        }

        private static void Takt(int takt)
        {
            try
            {
                if (_letzter < 0 || takt < _letzter || takt - _letzter > 5) { Alle.Clear(); if (takt > 100) Verwaiste(); }   // neue Mission / geladen
                _letzter = takt;
                KiTaktik.Takt(takt);
                if (takt % 20 != 3) return;
                for (int k = Alle.Count - 1; k >= 0; k--)
                {
                    var a = Alle[k];
                    a.Leute.RemoveAll(i => !Lebt(i, a.Spieler) || *(short*)(KiBurgring.Einheit(i) + 0x930) != a.Trupp);
                    if (a.Leute.Count == 0 || (uint)*(int*)(KiBurgring.Trupp(a.Trupp) + 0x34) != a.Uid) { Alle.RemoveAt(k); Aufgeloest++; }
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[KiTrupps] " + ex); } }
        }

        // Einheiten mit Patrouillen- bis Hauptheerrolle, deren Trupp in keinem KI-Slot steht
        private static void Verwaiste()
        {
            for (int p = 1; p <= 8; p++)
            {
                if (!KiBurgring.IstKi(p)) continue;
                var slots = new HashSet<int>();
                for (int s = 0; s < 300; s++) { int t = *(short*)(KiBurgring.Spieler(p) + 0x48A0 + s * 2); if (t > 0) slots.Add(t); }
                for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
                {
                    if (!Lebt(i, p)) continue;
                    byte* e = KiBurgring.Einheit(i);
                    int t = *(short*)(e + 0x930), rolle = *(short*)(e + 0xA82), typ = *(short*)(e + 0x6E6);
                    if (t <= 0 || slots.Contains(t) || rolle < 12 || rolle > 20 || rolle == 14 || rolle == 15 || !Kaempfer(typ)) continue;
                    Einteilen(i, t); Eingesammelt++;
                }
            }
            if (Eingesammelt > 0) Plugin.Log.LogInfo($"[KiTrupps] after loading, {Eingesammelt} units were returned to their role.");
        }

        internal static bool Kaempfer(int typ) => (typ >= 22 && typ <= 28) || (typ >= 70 && typ <= 76) || (typ >= 78 && typ <= 85);
    }
}
