// ai_target_choice – Gegnerwahl, Angriff erst nach Provokation, Raubgegner und Mindestgröße der Raubtrupps je KI.
// Eigener Nachbau der aic-tactics-Felder AttackTargetPolicy, AttackActivation, RaidEnemyScope, RaidMinGroupSize (nur Schema/Anleitung gelesen).
// Grundlage daten\261210_Abgleich_aic_tactics.md (B1):
//   0x2B012 Aufruf der Zielwahl 0x2F670 → danach Nachwahl(p): +0x2BD8 = Angriffsziel, +0x2BD4 = Raubgegner.
//   0x3C380 Aufruf „Angriff starten?“ 0x2FEF0 → Start(p): 0 = kein Angriff.   0x3E37A Aufruf Raubgröße 0x2CC10 → Raubgroesse(p, n).
// Läuft Konter (KiAngriffDE) oder Verbündetenhilfe (PB+0x384C ≠ 0), bleibt alles unangetastet; laufende Angriffe behalten ihr Ziel.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class KiZielwahl
    {
        internal static int Wahlen, Umgelenkt, Gesperrt, RaubGesperrt;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ZielFn(int spieler);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StartFn(int spieler);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RaubFn(int spieler, int groesse);
        private static ZielFn _ziel; private static StartFn _start; private static RaubFn _raub;
        private static int _takt;
        private static bool _fehler;
        private static readonly int[] _gemerkt = new int[9], _angreifer = new int[9], _angriffTakt = new int[9];
        private static readonly bool[] _provoziert = new bool[9];

        internal static void Starten(IntPtr basis, long zielZelle, long startZelle, long raubZelle, ConfigFile cfg)
        {
            KiBurgring.Starten(basis);
            KiTaktik.Standard("AttackTargetPolicy", "Inherit", "ai_target_choice: whom the AI attacks. Inherit = as the game; LowestPopulation = fewest civilians; FewestTroops; LowestCombatPower; Random; LastAggressor = whoever last threatened its castle.", "Inherit", "LowestPopulation", "FewestTroops", "LowestCombatPower", "Random", "LastAggressor");
            KiTaktik.Standard("UntilDefeated", false, "ai_target_choice: keep a chosen target until the opponent is defeated.");
            KiTaktik.Standard("AttackActivation", "Immediate", "ai_target_choice: AfterProvocation = the AI only attacks and raids once it has been attacked.", "Immediate", "AfterProvocation");
            KiTaktik.Standard("ThreatPower", 100, "ai_target_choice: from this combat power of enemy troops near its own castle on, the AI counts as attacked.", 1, 100000);
            KiTaktik.Standard("CombatTicks", 200, "ai_target_choice: or this many ticks of combat (own soldiers lose hit points) while enemies are near.", 1, 9600);
            KiTaktik.Standard("LossPower", 100, "ai_target_choice: or this much lost own combat power while enemies are near.", 1, 100000);
            KiTaktik.Standard("WindowTicks", 800, "ai_target_choice: someone counts as the last aggressor for this many ticks (800 = one month).", 32, 9600);
            KiTaktik.Standard("RaidEnemyScope", "PrimeTarget", "ai_target_choice: AnyEnemy = raids go against the nearest enemy instead of the attack target.", "PrimeTarget", "AnyEnemy");
            SimTakt.Anmelden("kizielwahl", Takt, "ai_target_choice");
            _ziel = Nachwahl; _start = Start; _raub = Raubgroesse;
            *(long*)startZelle = Marshal.GetFunctionPointerForDelegate(_start).ToInt64();
            *(long*)raubZelle = Marshal.GetFunctionPointerForDelegate(_raub).ToInt64();
            *(long*)zielZelle = Marshal.GetFunctionPointerForDelegate(_ziel).ToInt64();
        }

        private static void Fehler(Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_target_choice] " + ex); } }
        private static bool Ist(int p, string feld, string wert) => string.Equals(KiTaktik.Text(p, feld), wert, StringComparison.OrdinalIgnoreCase);
        private static bool Gueltig(int p) => p >= 1 && p <= 8 && KiBurgring.IstKi(p);

        private static void Takt(int takt)
        {
            if (takt < _takt) for (int p = 0; p < 9; p++) { _gemerkt[p] = _angreifer[p] = _angriffTakt[p] = _wert[p] = 0; _provoziert[p] = false; Array.Clear(_kontakt, 0, 81); Array.Clear(_dauer, 0, 81); Array.Clear(_verlust, 0, 81); }
            _takt = takt;
            KiTaktik.Takt(takt);
            if (takt % 40 != 11) return;
            for (int p = 1; p <= 8; p++)
            {
                if (!KiBurgring.IstKi(p)) continue;
                if (!_provoziert[p] && *(int*)(KiBurgring.Spieler(p) + 0x3924) > 0) _provoziert[p] = true;   // Zahl bisheriger Angriffe, steht im Spielstand
                int best = 0, jetzt = EigenerWert(p, out long hp);
                bool schaden = hp < _hp[p];   // Kampf = die eigenen Soldaten haben seit der letzten Prüfung Lebenspunkte verloren
                for (int q = 1; q <= 8; q++)
                {
                    if (!KiBurgring.IstFeind(p, q)) continue;
                    int v = *(int*)(KiBurgring.Spieler(p) + 0x38B8 + q * 4);   // Kampfwert von q nahe der Burg von p (nativ, 0x181340)
                    // drei Auslöser (Nachbau ProvocationRules): Stärke der Feinde, Dauer der Berührung, eigene Verluste – im Fenster WindowTicks
                    if (v > 0) { if (_takt - _kontakt[p, q] > KiTaktik.Zahl(p, "WindowTicks")) _dauer[p, q] = _verlust[p, q] = 0; _kontakt[p, q] = _takt; if (schaden) _dauer[p, q] += 40; _verlust[p, q] += Math.Max(0, _wert[p] - jetzt); }
                    bool ausgeloest = v >= KiTaktik.Zahl(p, "ThreatPower") || (v > 0 && (_dauer[p, q] >= KiTaktik.Zahl(p, "CombatTicks") || _verlust[p, q] >= KiTaktik.Zahl(p, "LossPower")));
                    if (!ausgeloest || v <= best) continue;
                    best = v; _angreifer[p] = q; _angriffTakt[p] = takt; _provoziert[p] = true;
                }
                _wert[p] = jetzt; _hp[p] = hp;
            }
        }

        private static readonly int[,] _kontakt = new int[9, 9], _dauer = new int[9, 9], _verlust = new int[9, 9];
        private static readonly int[] _wert = new int[9];
        private static readonly long[] _hp = new long[9];
        private static int EigenerWert(int p, out long hp)
        {
            int w = 0; hp = 0;
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++) { byte* e = KiBurgring.Einheit(i); int t = *(short*)(e + 0x6E6); if (*(short*)(e + 0x6EE) == p && *(short*)(e + 0x6E4) == 2 && *(short*)(e + 0x8F8) == 0 && Soldat(t)) { w += KiBurgring.Kampfwert(t); hp += *(int*)(e + 0xA20); } }
            return w;
        }

        private static void Nachwahl(int p)
        {
            try
            {
                if (!Gueltig(p)) return;
                byte* s = KiBurgring.Spieler(p);
                if (*(int*)(s + 0x384C) != 0) return;
                Wahlen++;
                if (*(int*)(s + 0x2BA4) <= 1)
                {
                    int q = 0, alt = *(int*)(s + 0x2BD8);
                    if (KiTaktik.Schalter(p, "UntilDefeated") && Lebt(p, _gemerkt[p])) q = _gemerkt[p];
                    else if (Array.Exists(Arten, a => Ist(p, "AttackTargetPolicy", a))) q = Waehle(p);   // Inherit, InheritPerAttack und Tippfehler: wie das Spiel
                    if (q > 0) { if (q != alt) Umgelenkt++; *(int*)(s + 0x2BD8) = q; *(int*)(s + 0x2BD4) = q; }
                    // UntilDefeated merkt nur ein selbst gewähltes Ziel; LastAggressor ohne Angreifer wartet weiter auf einen
                    if (q > 0 || Ist(p, "AttackTargetPolicy", "Inherit")) _gemerkt[p] = *(int*)(s + 0x2BD8);
                }
                if (Ist(p, "RaidEnemyScope", "AnyEnemy")) { int q = Naechster(p); if (q > 0) *(int*)(s + 0x2BD4) = q; }
            }
            catch (Exception ex) { Fehler(ex); }
        }

        private static int Start(int p)
        {
            try
            {
                if (!Gueltig(p) || *(int*)(KiBurgring.Spieler(p) + 0x384C) != 0 || !Ist(p, "AttackActivation", "AfterProvocation") || _provoziert[p]) return 1;
                Gesperrt++;
                return 0;
            }
            catch (Exception ex) { Fehler(ex); return 1; }
        }

        private static int Raubgroesse(int p, int n)
        {
            try
            {
                if (!Gueltig(p)) return n;
                if (Ist(p, "AttackActivation", "AfterProvocation") && !_provoziert[p]) { RaubGesperrt++; return 30000; }
                return n;   // RaidMinGroupSize gilt je Teilgruppe (KiRaub), nie als Startgröße: sonst zöge eine KI mit kleiner Raubquote nie los
            }
            catch (Exception ex) { Fehler(ex); return n; }
        }

        // Feind mit lebendem Lord (Typ 55)
        private static bool Lebt(int p, int q)
        {
            if (!KiBurgring.IstFeind(p, q)) return false;
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
            {
                byte* e = KiBurgring.Einheit(i);
                if (*(short*)(e + 0x6E6) == 55 && *(short*)(e + 0x6EE) == q && *(short*)(e + 0x6E4) == 2 && *(short*)(e + 0x8F8) == 0) return true;
            }
            return false;
        }

        private static bool Soldat(int typ) => (typ >= 22 && typ <= 28) || (typ >= 70 && typ <= 76) || (typ >= 78 && typ <= 85);

        private static readonly string[] Arten = { "LowestPopulation", "FewestTroops", "LowestCombatPower", "Random", "LastAggressor" };
        private static int Waehle(int p)
        {
            string art = KiTaktik.Text(p, "AttackTargetPolicy");
            var feinde = new List<int>();
            for (int q = 1; q <= 8; q++) if (Lebt(p, q)) feinde.Add(q);
            if (feinde.Count == 0) return 0;
            if (art.Equals("LastAggressor", StringComparison.OrdinalIgnoreCase))
                return _angreifer[p] > 0 && _takt - _angriffTakt[p] <= KiTaktik.Zahl(p, "WindowTicks") && feinde.Contains(_angreifer[p]) ? _angreifer[p] : 0;
            if (art.Equals("Random", StringComparison.OrdinalIgnoreCase))
                return feinde[(int)((uint)(_takt / 800 * 2654435761L + p * 40503) >> 8) % feinde.Count];   // fest aus Takt und Spieler (gleich auf allen Rechnern)
            var zivil = new int[9]; var truppen = new int[9]; var wert = new int[9];
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
            {
                byte* e = KiBurgring.Einheit(i);
                int q = *(short*)(e + 0x6EE), typ = *(short*)(e + 0x6E6);
                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x8F8) != 0 || q < 1 || q > 8) continue;
                if (Soldat(typ)) { truppen[q]++; wert[q] += KiBurgring.Kampfwert(typ); } else zivil[q]++;
            }
            int[] mass = art.Equals("LowestPopulation", StringComparison.OrdinalIgnoreCase) ? zivil : art.Equals("FewestTroops", StringComparison.OrdinalIgnoreCase) ? truppen : wert;
            int best = feinde[0];
            foreach (int q in feinde) if (mass[q] < mass[best]) best = q;
            return best;
        }

        private static int Naechster(int p)
        {
            if (!KiBurgring.Bergfried(p, out int x, out int y)) return 0;
            int best = 0, ab = int.MaxValue;
            for (int q = 1; q <= 8; q++)
            {
                if (!Lebt(p, q) || !KiBurgring.Bergfried(q, out int kx, out int ky)) continue;
                int d = Math.Max(Math.Abs(kx - x), Math.Abs(ky - y));
                if (d < ab) { ab = d; best = q; }
            }
            return best;
        }
    }
}
