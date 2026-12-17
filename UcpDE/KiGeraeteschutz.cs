// ai_siege_screen – die Belagerungswachen der KI (AIC AttUnitSiegeDef, Slots 190/191) schützen Geräte und Zelte.
// Eigener Nachbau nach der Anleitung von aic-tactics 1.0.2 („EngineApproach“; Code nicht gelesen).
// Vanilla 0x3CAC0 (Zustände 3/4): jeder Trupp läuft die Liste eigener Katapulte/Triboke/Feuerballisten (39, 40, 77; 0x2D600 → Gr+0x5B4,
// Anzahl +0x5DE, Index +0x5DC) ab; beide zusammen. Ist die Liste leer (Zelte bauen noch), bekommen sie keinen Befehl.
// Hook 0x3CC47 (CALL 0x11B520): der zweite Trupp nimmt das Gerät eine halbe Runde weiter; Nahkämpfer stehen SiegeScreenForward Kacheln
// vor dem Gerät Richtung Zielburg (höchstens halber Weg), Schützen ebenso weit dahinter. Leere Liste: Simulationstakt schickt die Trupps zu den Zelten der KI.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using SHCDESE.API;
using SHCDESE.Interop.Enums;

namespace UcpDE
{
    internal static unsafe class KiGeraeteschutz
    {
        internal static int Aufrufe, Verlegt, Unveraendert, Zelte;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SchirmFn(int trupp, int spieler, int nr, int xy);
        private static SchirmFn _fn;
        private static int _takt;
        private static bool _fehler;
        private static readonly Dictionary<int, (int Xy, int Takt)> _zeltBefehl = new Dictionary<int, (int, int)>();   // Trupp → letztes Zelt

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            KiTrupps.Starten(basis);
            KiTaktik.Standard("SiegeScreen", "EngineApproach", "ai_siege_screen: EngineApproach (guards spread over siege engines and tents, melee units in front) or Native.", "EngineApproach", "Native");
            KiTaktik.Standard("SiegeScreenForward", 4, "ai_siege_screen: melee guards stand this many tiles in front of the siege engine.", 0, 10);
            KiTaktik.Standard("SiegeScreenExtraGroups", 0, "ai_siege_screen: this many extra guard troop groups are split off while siege engines stand (no new troops).", 0, 6);
            KiTaktik.Standard("PatrolMinSize", 4, "ai_siege_screen: smallest troop group allowed to remain after splitting.", 1, 50);
            SimTakt.Anmelden("kigeraeteschutz", Takt, "ai_siege_screen");
            _fn = Schirm;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
        }

        private static bool An(int p) => string.Equals(KiTaktik.Text(p, "SiegeScreen"), "EngineApproach", StringComparison.OrdinalIgnoreCase);

        // Rückgabe 0 = Vanilla-Ziel behalten, sonst x << 16 | y
        private static int Schirm(int t, int p, int nr, int xy)
        {
            try
            {
                Aufrufe++;
                if (p < 1 || p > 8 || t <= 0 || t >= 0x2800 || !An(p)) return 0;
                byte* tr = KiBurgring.Trupp(t);
                int x = (short)(xy >> 16), y = (short)(xy & 0xFFFF), n = *(short*)(tr + 0x5DE);
                if (nr == 1 && n > 1 && n <= 9 && KiBurgring.SlotTrupp(p, 190) != 0)
                {
                    int k = (*(short*)(tr + 0x5DC) + n / 2) % n;
                    x = *(short*)(tr + 0x5B4 + k * 4); y = *(short*)(tr + 0x5B6 + k * 4);
                }
                Vor(p, t, ref x, ref y);
                int neu = (x << 16) | (y & 0xFFFF);
                if (neu == xy) { Unveraendert++; return 0; }
                Verlegt++;
                return neu;
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_siege_screen] " + ex); } return 0; }
        }

        // Nahkampftrupp: bis SiegeScreenForward Kacheln Richtung Zielburg (höchstens halber Weg), Schützen ebenso weit zurück; sofern frei und erreichbar
        private static void Vor(int p, int t, ref int x, ref int y)
        {
            int a = KiBurgring.Anfuehrer(t);
            if (a == 0) return;
            byte* e = KiBurgring.Einheit(a);
            int seite = KiBurgring.Fern(*(short*)(e + 0x6E6)) ? -1 : 1;   // Schützen stehen hinter dem Gerät (bis 0.21.2: gar nicht verlegt)
            int q = *(int*)(KiBurgring.Spieler(p) + 0x2BD8);
            if (!KiBurgring.IstFeind(p, q) || !KiBurgring.Bergfried(q, out int kx, out int ky)) return;
            double dx = kx - x, dy = ky - y, len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            for (int f = (int)Math.Min(KiTaktik.Zahl(p, "SiegeScreenForward"), len / 2); f > 0; f--)
            {
                int nx = x + seite * (int)Math.Round(dx / len * f), ny = y + seite * (int)Math.Round(dy / len * f);
                if (!KiBurgring.Frei(KiBurgring.Kachel(nx, ny)) || !KiBurgring.Erreichbar(p, *(short*)(e + 0x71C), *(short*)(e + 0x71E), nx, ny)) continue;
                x = nx; y = ny;
                return;
            }
        }

        private static void Takt(int takt)
        {
            if (takt < _takt) _zeltBefehl.Clear();
            _takt = takt;
            KiTaktik.Takt(takt);
            if (takt % 50 != 23) return;
            try
            {
                for (int p = 1; p <= 8; p++)
                {
                    if (!KiBurgring.IstKi(p) || !An(p)) continue;
                    int z = *(int*)(KiBurgring.Spieler(p) + 0x2BA4);
                    bool geraet = (z == 3 || z == 4) && GeraetDa(p);
                    Zusatz(p, geraet, takt);
                    if ((z != 3 && z != 4) || geraet) continue;
                    var zelte = ZelteVon(p);
                    if (zelte.Count == 0) continue;
                    for (int nr = 0; nr < 2; nr++)
                    {
                        int t = KiBurgring.SlotTrupp(p, 190 + nr);
                        if (t == 0) continue;
                        byte* e = KiBurgring.Einheit(KiBurgring.Anfuehrer(t));
                        if (*(short*)(e + 0x8FE) <= 0x60) continue;   // Anführer kämpft
                        var (x, y) = zelte[nr * (zelte.Count / 2) % zelte.Count];
                        Vor(p, t, ref x, ref y);
                        int xy = (x << 16) | (y & 0xFFFF), ax = *(short*)(e + 0x71C), ay = *(short*)(e + 0x71E);
                        if (_zeltBefehl.TryGetValue(t, out var alt) && alt.Xy == xy && takt - alt.Takt < 600) continue;
                        if (Math.Max(Math.Abs(ax - x), Math.Abs(ay - y)) <= 5 || !KiBurgring.Erreichbar(p, ax, ay, x, y)) continue;
                        _zeltBefehl[t] = (xy, takt);
                        if (GameTribeManagerAPI.Instance.IssueMoveHereCommand(t, x, y, false, 0, TribeMoveType.NoChange)) Zelte++;
                    }
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_siege_screen] tick: " + ex); } }
        }

        // Zusatzwachen: vom größeren Wachtrupp abteilen, jeder an ein eigenes Gerät (Liste von Slot 190, Gr+0x5B4); ohne Geräte zurück in ihre Rolle
        private static void Zusatz(int p, bool geraet, int takt)
        {
            var da = KiTrupps.Von(p, "wache");
            int extra = geraet ? KiTaktik.Zahl(p, "SiegeScreenExtraGroups") : 0, min = KiTaktik.Zahl(p, "PatrolMinSize");
            while (da.Count > extra) { KiTrupps.Entlassen(da[da.Count - 1]); da.RemoveAt(da.Count - 1); }
            if (extra == 0) return;
            int t190 = KiBurgring.SlotTrupp(p, 190), t191 = KiBurgring.SlotTrupp(p, 191);
            if (t190 == 0) return;
            if (da.Count < extra)
            {
                var a = KiTrupps.Mitglieder(p, t190);
                var b = t191 == 0 ? new List<int>() : KiTrupps.Mitglieder(p, t191);
                var gross = a.Count >= b.Count ? a : b;
                int summe = a.Count + b.Count;
                foreach (var x in da) summe += x.Leute.Count;
                int je = summe / (da.Count + (t191 == 0 ? 2 : 3));
                if (je >= min && gross.Count - je >= min)
                {
                    gross.Remove(KiBurgring.Anfuehrer(gross == a ? t190 : t191));
                    KiTrupps.Abzweigen(p, gross.GetRange(gross.Count - je, je), "wache", da.Count);
                }
            }
            byte* liste = KiBurgring.Trupp(t190);
            int n = *(short*)(liste + 0x5DE), idx = *(short*)(liste + 0x5DC);
            if (n <= 0 || n > 9) return;
            var alle = KiTrupps.Von(p, "wache");
            for (int k = 0; k < alle.Count; k++)
            {
                var w = alle[k];
                int anf = KiBurgring.Anfuehrer(w.Trupp);
                if (anf == 0) continue;
                byte* e = KiBurgring.Einheit(anf);
                if (*(short*)(e + 0x8FE) <= 0x60) continue;   // kämpft
                int punkt = (Math.Max(0, idx) + (k + 2) * n / (alle.Count + 2)) % n;
                int x = *(short*)(liste + 0x5B4 + punkt * 4), y = *(short*)(liste + 0x5B6 + punkt * 4);
                Vor(p, w.Trupp, ref x, ref y);
                int xy = (x << 16) | (y & 0xFFFF);
                if ((w.A == xy && takt - (long)w.Befehl < 600) || !KiBurgring.Erreichbar(p, *(short*)(e + 0x71C), *(short*)(e + 0x71E), x, y)) continue;
                w.A = xy; w.Befehl = takt;
                GameTribeManagerAPI.Instance.IssueMoveHereCommand(w.Trupp, x, y, false, 0, TribeMoveType.NoChange);
            }
        }

        // hat das Team von p ein fertiges Katapult, Tribok oder eine Feuerballiste (dieselbe Prüfung wie 0x2D600)?
        private static bool GeraetDa(int p)
        {
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
            {
                byte* e = KiBurgring.Einheit(i);
                int typ = *(short*)(e + 0x6E6);
                if ((typ == 39 || typ == 40 || typ == 77) && *(short*)(e + 0x6E4) != 0 && e[0xA56] == 3 && !KiBurgring.IstFeind(p, *(short*)(e + 0x6EE))) return true;
            }
            return false;
        }

        private static List<(int X, int Y)> ZelteVon(int p)
        {
            var l = new List<(int, int)>();
            byte* bs = KiBurgring.B + KiBurgring.GEB;
            int n = Math.Min(*(int*)(bs + 0x50), 20000);
            for (int i = 1; i < n; i++)
            {
                byte* g = bs + (long)i * 0x32C;
                int typ = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) == 2 && *(short*)(g + 0x132) == p && (typ == 54 || (typ >= 80 && typ <= 84))) l.Add((*(short*)(g + 0x15A), *(short*)(g + 0x15C)));
            }
            return l;
        }
    }
}
