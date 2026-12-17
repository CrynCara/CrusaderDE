// Storm helpers for the AI (own work, from the DE code only):
// ai_idle_attackers – melee troops of an attack that stand around get a target they can reach.
//   In storm state 5 the game orders each attack group through 0x122B40 (order 0x3F2 = walls). Units for which the wall search finds nothing stay
//   idle: attack diggers when the enemy has no moat (0x3B980 returns at once), mixed groups whose walls are only reachable by climbing, groups
//   without military targets, patrols with a blocked waypoint. The building search 0x111D90 exists but is only used with "improved sieging".
//   Here every idle unit gets a wall (0x111620) or else a building (0x111D90) from the game's own target lists (only tiles in the attackers' area),
//   with the same fields as 0x122F57.
// ai_ladder_retry – idle ladder carriers try again. The game sends them exactly once, when the storm starts (0x3C6C5 -> 0x2B2C0). The same function is
//   called again; it only reaches carriers without an order. The spot search 0x111C00 stays the game's (or SHCDE Fixes' "SmarterSiegeLaddermen").
using System;
using System.Runtime.InteropServices;
using SHCDESE.API;

namespace UcpDE
{
    internal static unsafe class KiSturm
    {
        internal static int Beauftragt, Mauer, Gebaeude, OhneZiel, KeinWeg, LeiterRufe, LeiterNeu;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SuchFn(IntPtr ziele, int einheit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WegFn(IntPtr einheiten, int einheit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LaufFn(IntPtr einheiten, int einheit, int x, int y, int null5);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LeiterFn(IntPtr ki, int spieler);
        private static SuchFn _mauer, _haus; private static WegFn _weg; private static LaufFn _lauf; private static LeiterFn _leiter;
        private static bool _ziele, _leitern, _fehler;
        private static int _letzter = int.MaxValue, _zeilen;
        private static readonly int[] _x = new int[0x4000], _y = new int[0x4000], _seit = new int[0x4000], _id = new int[0x4000];
        private static readonly int[] _leiterTakt = new int[9];
        // Angriffsplätze mit Sturmauftrag: 11/12 Sturmtrupps, 15/16 Patrouillen, 17 Gräber, 190/191 Gerätewachen, 192–199 Hauptheer.
        // Nicht: 13 Leitern, 14 Ingenieure, 18, 186–189 Rückhalt/Sammelplatz.
        private static readonly int[] Plaetze = { 11, 12, 15, 16, 17, 190, 191, 192, 193, 194, 195, 196, 197, 198, 199 };
        private const int LeiterPlatz = 13;

        internal static void Starten(IntPtr basis, bool ziele)
        {
            KiBurgring.Starten(basis);
            byte* b = KiBurgring.B;
            if (ziele) _ziele = true; else _leitern = true;
            if (_mauer != null) return;
            _mauer = (SuchFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + 0x111620), typeof(SuchFn));
            _haus = (SuchFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + 0x111D90), typeof(SuchFn));
            _weg = (WegFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + 0x1946A0), typeof(WegFn));
            _lauf = (LaufFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + 0x196280), typeof(LaufFn));
            _leiter = (LeiterFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + 0x2B2C0), typeof(LeiterFn));
            SimTakt.Anmelden("kisturm", Takt, ziele ? "ai_idle_attackers" : "ai_ladder_retry");
        }

        private static void L(string s) { if (_zeilen++ < 200) Plugin.Log.LogInfo(s); }

        private static void Takt(int takt)
        {
            if (takt < _letzter) { Array.Clear(_id, 0, _id.Length); Array.Clear(_leiterTakt, 0, 9); }
            _letzter = takt;
            if (takt % 40 != 27) return;
            try
            {
                for (int p = 1; p <= 8; p++)
                {
                    if (!KiBurgring.IstKi(p)) continue;
                    int zustand = *(int*)(KiBurgring.Spieler(p) + 0x2BA4);
                    if (zustand != 5 && zustand != 6) continue;
                    if (_ziele) foreach (int s in Plaetze) { int t = KiBurgring.SlotTrupp(p, s); if (t > 0) Trupp(p, t, zustand, takt); }
                    if (_leitern && zustand == 5) Leitern(p, takt);
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_idle_attackers/ai_ladder_retry] " + ex); } }
        }

        // Wie lange steht die Einheit schon ohne Auftrag am selben Fleck? (-1 = beschäftigt)
        private static int Steht(int i, int takt)
        {
            byte* e = KiBurgring.Einheit(i);
            int id = *(int*)(e + 0x6F0), x = *(short*)(e + 0x71C), y = *(short*)(e + 0x71E);
            if ((ushort)*(short*)(e + 0x918) > 2) { _id[i] = 0; return -1; }
            if (_id[i] != id || _x[i] != x || _y[i] != y) { _id[i] = id; _x[i] = x; _y[i] = y; _seit[i] = takt; return 0; }
            return takt - _seit[i];
        }

        private static void Trupp(int p, int t, int zustand, int takt)
        {
            int warten = zustand == 5 ? 400 : 800, neu = 0, ohne = 0;   // nach der Bresche länger: die Gruppe hat eigene Befehle
            foreach (int i in KiTrupps.Mitglieder(p, t))
            {
                int typ = *(short*)(KiBurgring.Einheit(i) + 0x6E6);
                if (!KiTrupps.Kaempfer(typ) || KiBurgring.Fern(typ) || typ == 79 || typ == 82) continue;   // Fernkämpfer und Heiler stehen mit Absicht
                if (Steht(i, takt) < warten) continue;
                _seit[i] = takt;   // nächster Versuch erst nach derselben Wartezeit
                if (Auftrag(p, t, i)) neu++; else ohne++;
            }
            if (neu > 0) L($"[ai_idle_attackers] player {p}: group {t}, {neu} idle units sent to a target, {ohne} without a reachable one (storm state {zustand}).");
        }

        internal static bool Auftrag(int p, int t, int i)
        {
            byte* b = KiBurgring.B; byte* e = KiBurgring.Einheit(i);
            byte* obj = b + 0x2E76F10;
            var o = new IntPtr(obj); var einh = new IntPtr(b + KiBurgring.EIN);
            bool mauer = _mauer(o, i) != 0 && Gueltig(p, *(int*)(obj + 8), true);
            if (!mauer && !(_haus(o, i) != 0 && Gueltig(p, *(int*)(obj + 8), false))) { OhneZiel++; return false; }
            int x = *(int*)obj, y = *(int*)(obj + 4), ziel = *(int*)(obj + 8), zy = *(short*)(b + 0x3AAE2A4 + (long)ziel * 2);
            short alt = *(short*)(e + 0x918), alt2 = *(short*)(e + 0x95A); int altZiel = *(int*)(e + 0xA00);
            *(short*)(e + 0x918) = 0x65; *(int*)(e + 0xA00) = ziel;
            *(short*)(e + 0xA42) = (short)zy; *(short*)(e + 0xA40) = (short)(ziel - *(int*)(b + 0x402FF2C + (long)zy * 12));
            *(short*)(e + 0x95A) = 0x3F2;
            int* klettern = (int*)(b + 0x60AD6E8); int vorher = *klettern;
            bool ok = _weg(einh, i) != 0;
            if (!ok) { *klettern = 0; ok = _lauf(einh, i, x, y, 0) != 0; *klettern = vorher; }
            if (!ok) { *(short*)(e + 0x918) = alt; *(short*)(e + 0x95A) = alt2; *(int*)(e + 0xA00) = altZiel; KeinWeg++; return false; }
            Beauftragt++; if (mauer) Mauer++; else Gebaeude++;
            return true;
        }

        // Die Ziellisten werden nur im Sturmtakt neu gefüllt: steht dort noch etwas vom Feind?
        private static bool Gueltig(int p, int ziel, bool mauer)
        {
            if (ziel <= 0 || ziel >= 0x4E520) return false;
            byte* b = KiBurgring.B;
            if (mauer) return (*(int*)(b + 0x48F71B0 + (long)ziel * 4) & 0x100) != 0 && KiBurgring.IstFeind(p, (b[0x4E79D90 + ziel] & 7) + 1);
            int nr = *(short*)(b + 0x4B6AA50 + (long)ziel * 2);
            if (nr <= 0 || nr >= *(int*)(b + KiBurgring.GEB + 0x50)) return false;
            byte* g = b + KiBurgring.GEB + (long)nr * 0x32C;
            return *(short*)(g + 0x12C) == 2 && KiBurgring.IstFeind(p, *(short*)(g + 0x132));
        }

        private static void Leitern(int p, int takt)
        {
            int t = KiBurgring.SlotTrupp(p, LeiterPlatz);
            if (t <= 0 || (_leiterTakt[p] > 0 && takt < _leiterTakt[p])) return;
            int warten = 0;
            var leute = KiTrupps.Mitglieder(p, t);
            foreach (int i in leute) if (*(short*)(KiBurgring.Einheit(i) + 0x6E6) == 29 && Steht(i, takt) >= 400) warten++;
            if (warten == 0) return;
            _leiterTakt[p] = takt + 400;
            int vor = Unterwegs(leute);
            _leiter(new IntPtr(KiBurgring.B + 0x404C950), p);
            int neu = Unterwegs(leute) - vor;
            LeiterRufe++; LeiterNeu += Math.Max(0, neu);
            if (neu > 0) L($"[ai_ladder_retry] player {p}: {neu} of {warten} idle ladder carriers sent again.");
        }

        private static int Unterwegs(System.Collections.Generic.List<int> leute) { int n = 0; foreach (int i in leute) if (*(short*)(KiBurgring.Einheit(i) + 0x918) == 0x67) n++; return n; }
    }
}
