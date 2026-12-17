// o_ai_ally_relief – KI-Verbündete helfen einander mit Truppen.
// Idee wie aic-tactics „Ally help/Relief“ (nur Beschreibung gelesen); eigene Umsetzung nach daten\261209_RE_KI_Taktik_frei.md (1.3, Entwurf A):
// DE kennt den Hilfe-Modus 2 (Spielerblock +0x384C = 2, Bittsteller +0x38E4), setzt ihn aber nur, wenn ein Mensch eine KI um Hilfe bittet
// (0xD7580). Im Modus 2 schickt der Angriffssteuerer 0x3C2E0 das ganze Angriffsheer zum Bergfried des Bittstellers; bei Modus 0 holt 0x3D560
// es wieder heim. Hier (C#, Simulationstakt, alle 40 Takte): ist ein KI-Verbündeter bedroht (+0x3820 = 1 oder Feindwert +0x38E0 ≥ Schwelle),
// setzt eine untätige KI desselben Teams (kein eigener Angriff +0x2BA4 = 0, nicht selbst bedroht, Modus 0, genug Angriffstruppen +0x30F0)
// Modus 2 mit diesem Bittsteller. Beendet wird nur der eigene Eintrag (Modus 2 und +0x38E4 = Bittsteller): Verbündeter ruhig seit
// [Verbuendetenhilfe] RuheTakte und MindestTakte vorbei, Helfer selbst bedroht, HoechstTakte erreicht. Danach Pause.
// Absprache KiAngriffDE (Konter nutzt Modus 1 desselben Felds): nur bei Modus 0 setzen, nie einen fremden Eintrag ändern.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Verbuendetenhilfe
    {
        internal static int Gestartet, Beendet;
        private const long PB = 0x379ADD0, KI = 0x8574C44, TEAM = 0x37EDF3C;
        private const int PBS = 0x583C, MODUS = 0x384C, BITTE = 0x38E4, BEDROHT = 0x3820, FEINDWERT = 0x38E0, HEER = 0x30F0, ANGRIFF = 0x2BA4;
        private static byte* _b;
        private static ConfigEntry<int> _schwelle, _minTruppen, _ruhe, _minDauer, _maxDauer, _pause;
        private static ConfigEntry<bool> _log;
        private static readonly Dictionary<int, (int bittsteller, int seit, int ruhigSeit)> _hilfe = new Dictionary<int, (int, int, int)>();
        private static readonly int[] _pauseBis = new int[9];
        private static bool _fehler;
        private static int _zeilen, _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            KiTrupps.Starten(basis);
            KiTore.Starten();
            KiTaktik.Standard("AllyReliefGates", false, "o_ai_ally_relief: if the ally's castle is closed, a gate is held open for the relief (only with a share below 100).");
            KiTaktik.Standard("AllyRelief", true, "o_ai_ally_relief: this AI helps threatened AI allies with troops.");
            KiTaktik.Standard("AllyArmySharePercent", 75, "o_ai_ally_relief: this percentage of the idle attack army is sent (100 = whole army as in the game).", 0, 100);
            KiTaktik.Standard("AllyReliefTopUp", true, "o_ai_ally_relief: new recruits top up the relief to its share (only with a share below 100).");
            KiTaktik.Standard("AllyReliefKeep", false, "o_ai_ally_relief: the relief stands on the keep instead of in front of it (only with a share below 100).");
            KiTaktik.Standard("AllyReliefMinMonths", 0, "o_ai_ally_relief: minimum duration in months (-1 = [AllyRelief] MinTicks).", -1, 120);
            KiTaktik.Standard("AllyReliefMaxMonths", 12, "o_ai_ally_relief: maximum duration in months (-1 = [AllyRelief] MaxTicks).", -1, 120);
            KiTaktik.Standard("AllyReliefPauseMonths", 3, "o_ai_ally_relief: pause afterwards in months (-1 = [AllyRelief] PauseTicks).", -1, 120);
            KiTaktik.Standard("AllyReliefEnds", "Threatened,WaveReady,AllyCalm", "o_ai_ally_relief: what recalls the relief: Threatened (itself threatened), WaveReady (own attack starts), AllyCalm (ally calm).");
            _schwelle = cfg.Bind("AllyRelief", "Threshold", 100, "o_ai_ally_relief: enemy value around the keep (+0x38E0) from which an AI ally counts as threatened (in addition to the game flag +0x3820).");
            _minTruppen = cfg.Bind("AllyRelief", "MinTroops", 10, "o_ai_ally_relief: the helper needs at least this many attack troops (+0x30F0).");
            _ruhe = cfg.Bind("AllyRelief", "CalmTicks", 1200, "o_ai_ally_relief: the ally must be calm this long (simulation ticks, 40 = 1 s) before the relief goes home.");
            _minDauer = cfg.Bind("AllyRelief", "MinTicks", 2400, "o_ai_ally_relief: relief stays at least this long.");
            _maxDauer = cfg.Bind("AllyRelief", "MaxTicks", 24000, "o_ai_ally_relief: relief stays at most this long.");
            _pause = cfg.Bind("AllyRelief", "PauseTicks", 4800, "o_ai_ally_relief: afterwards the same AI does not help unprompted for this long.");
            _log = cfg.Bind("AllyRelief", "Log", true, "o_ai_ally_relief: write start and end of every relief to the log (max 200 lines).");
            SimTakt.Anmelden("verbuendetenhilfe", Takt, "o_ai_ally_relief");
        }

        private static readonly HashSet<int> _anteilig = new HashSet<int>();   // Helfer, die nur einen Teil ihres Heers geschickt haben
        private static int Monate(int p, string feld, int sonst) { int m = KiTaktik.Zahl(p, feld); return m < 0 ? sonst : m * 800; }

        // Teil des Heers: eigener Trupp „hilfe“ aus Kämpfern der Angriffsrollen, zum Bergfried des Verbündeten. false = kein Weg / keine Truppen
        private static bool Fuehren(int h, int a, int takt)
        {
            var da = KiTrupps.Von(h, "hilfe");
            var rest = new List<int>();
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
            {
                byte* e = KiBurgring.Einheit(i);
                int rolle = *(short*)(e + 0xA82);
                if (!KiTrupps.Lebt(i, h) || !KiTrupps.Kaempfer(*(short*)(e + 0x6E6)) || rolle < 13 || rolle > 20 || rolle == 14 || rolle == 15) continue;
                int t = *(short*)(e + 0x930);
                if (!KiTrupps.Alle.Exists(x => x.Trupp == t && x.Spieler == h)) rest.Add(i);
            }
            int schon = da.Count > 0 ? da[0].Leute.Count : 0;
            int soll = ((rest.Count + schon) * KiTaktik.Zahl(h, "AllyArmySharePercent") + 99) / 100;
            int neu = Math.Min(soll - schon, rest.Count);
            KiTrupps.Abteilung tr = da.Count > 0 ? da[0] : null;
            bool weg = Platz(h, a, tr != null && tr.Leute.Count > 0 ? tr.Leute[0] : rest.Count > 0 ? rest[0] : 0, out int x0, out int y0);
            int tor = 0;
            if (!weg)
            {
                // Burg zu: zur Außentür des nächsten Torhauses; steht jemand davor, geht es auf (der nächste Aufruf findet dann den Weg)
                int erste = tr != null && tr.Leute.Count > 0 ? tr.Leute[0] : rest.Count > 0 ? rest[0] : 0;
                if (erste > 0 && KiTaktik.Schalter(h, "AllyReliefGates"))
                    tor = KiTore.Naechstes(h, a, *(short*)(KiBurgring.Einheit(erste) + 0x71C), *(short*)(KiBurgring.Einheit(erste) + 0x71E), out x0, out y0);
                if (tor == 0) { if (tr != null) KiTrupps.Entlassen(tr); return false; }
            }
            if (tr == null) { if (neu <= 0 || (tr = KiTrupps.Abzweigen(h, rest.GetRange(0, neu), "hilfe", 0)) == null) return false; tr.Befehl = int.MinValue; }
            else if (neu > 0 && KiTaktik.Schalter(h, "AllyReliefTopUp") && takt % 400 < 40) { KiTrupps.Aufnehmen(tr, rest.GetRange(0, neu)); tr.Befehl = int.MinValue; }
            if (tor > 0)
            {
                if (tr.A != tor) { tr.A = tor; tr.Befehl = int.MinValue; }
                if (KiTore.Nahe(tor, tr.Leute, 9)) KiTore.Halten(tor, takt + 200);
                tr.B = 0;
            }
            else if (tr.A > 0)
            {
                if (tr.B == 0) { tr.B = 1; tr.Befehl = int.MinValue; }   // das Tor ist auf: hinein
                if (KiTore.Nahe(tr.A, tr.Leute, 9)) KiTore.Halten(tr.A, takt + 200);
            }
            if (takt - (long)tr.Befehl < 1200) return true;
            tr.Befehl = takt;
            SHCDESE.API.GameTribeManagerAPI.Instance.IssueMoveHereCommand(tr.Trupp, x0, y0, false, 0, SHCDESE.Interop.Enums.TribeMoveType.NoChange);
            return true;
        }

        // freie, erreichbare Kachel am Bergfried des Verbündeten (mit AllyReliefKeep auf ihm)
        private static bool Platz(int h, int a, int einheit, out int x, out int y)
        {
            x = y = 0;
            if (einheit <= 0 || !KiBurgring.Bergfried(a, out int kx, out int ky)) return false;
            byte* e = KiBurgring.Einheit(einheit);
            int ux = *(short*)(e + 0x71C), uy = *(short*)(e + 0x71E);
            if (KiTaktik.Schalter(h, "AllyReliefKeep"))
            {
                x = *(int*)(P(a) + 0x1D8); y = *(int*)(P(a) + 0x1DC);
                if (KiBurgring.Erreichbar(h, ux, uy, x, y)) return true;
            }
            for (int r = 3; r <= 14; r++)
                for (int k = 0; k < 16; k++)
                {
                    x = kx + 3 + (int)Math.Round(Math.Cos(k * Math.PI / 8) * r); y = ky + 3 + (int)Math.Round(Math.Sin(k * Math.PI / 8) * r);
                    if (KiBurgring.Frei(KiBurgring.Kachel(x, y)) && KiBurgring.Erreichbar(h, ux, uy, x, y)) return true;
                }
            return false;
        }

        private static byte* P(int p) => _b + PB + (long)p * PBS;
        private static bool IstKi(int p) => *(int*)(_b + KI + p * 4) > 0;
        private static int Team(int p) => *(int*)(_b + TEAM + p * 4);
        private static void L(string s) { if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo("[o_ai_ally_relief] " + s); }
        internal static bool Bedroht(int p) => *(int*)(P(p) + BEDROHT) != 0 || *(int*)(P(p) + FEINDWERT) >= _schwelle.Value;

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt) { _hilfe.Clear(); _anteilig.Clear(); Array.Clear(_pauseBis, 0, 9); }
                _letzterTakt = takt;
                KiTaktik.Takt(takt);
                if (takt % 40 != 23) return;
                // laufende Hilfen prüfen
                var ende = new List<int>();
                foreach (var kv in new List<KeyValuePair<int, (int bittsteller, int seit, int ruhigSeit)>>(_hilfe))
                {
                    int h = kv.Key, a = kv.Value.bittsteller;
                    byte* ph = P(h);
                    bool anteil = _anteilig.Contains(h);
                    if (!anteil && (*(int*)(ph + MODUS) != 2 || *(int*)(ph + BITTE) != a)) { ende.Add(h); continue; }   // fremd geändert / Spiel beendet
                    if (anteil && KiTrupps.Von(h, "hilfe").Count == 0) { ende.Add(h); _pauseBis[h] = takt + Monate(h, "AllyReliefPauseMonths", _pause.Value); continue; }   // aufgerieben
                    string enden = KiTaktik.Text(h, "AllyReliefEnds");
                    int ruhig = Bedroht(a) ? -1 : (kv.Value.ruhigSeit >= 0 ? kv.Value.ruhigSeit : takt);
                    _hilfe[h] = (a, kv.Value.seit, ruhig);
                    string grund = null;
                    if (*(int*)(ph + BEDROHT) != 0 && enden.Contains("Threatened")) grund = "helper itself threatened";
                    else if (anteil && *(int*)(ph + ANGRIFF) != 0 && enden.Contains("WaveReady")) grund = "own attack starts";
                    else if (takt - kv.Value.seit >= Monate(h, "AllyReliefMaxMonths", _maxDauer.Value)) grund = "max duration";
                    else if (enden.Contains("AllyCalm") && ruhig >= 0 && takt - ruhig >= _ruhe.Value && takt - kv.Value.seit >= Monate(h, "AllyReliefMinMonths", _minDauer.Value)) grund = "ally calm";
                    if (grund == null) { if (anteil) Fuehren(h, a, takt); continue; }
                    if (anteil) { foreach (var x in KiTrupps.Von(h, "hilfe")) if (x.A > 0) KiTore.Halten(x.A, takt + 800); KiTrupps.EntlasseAlle(h, "hilfe"); } else *(int*)(ph + MODUS) = 0;
                    ende.Add(h); Beendet++;
                    _pauseBis[h] = takt + Monate(h, "AllyReliefPauseMonths", _pause.Value);
                    L($"relief player {h} → {a} ended ({grund}) after {(takt - kv.Value.seit) / 40} s");
                }
                foreach (int h in ende) { _hilfe.Remove(h); _anteilig.Remove(h); }
                // ein Mensch hat um Hilfe gebeten (das Spiel setzt Modus 2): mit einem Anteil unter 100 nur diesen schicken
                for (int h = 1; h <= 8; h++)
                {
                    if (!IstKi(h) || _hilfe.ContainsKey(h) || *(int*)(P(h) + MODUS) != 2 || KiTaktik.Zahl(h, "AllyArmySharePercent") >= 100) continue;
                    int a = *(int*)(P(h) + BITTE);
                    if (a < 1 || a > 8 || IstKi(a) || Team(a) != Team(h)) continue;
                    *(int*)(P(h) + MODUS) = 0;
                    if (KiTaktik.Zahl(h, "AllyArmySharePercent") <= 0 || !Fuehren(h, a, takt)) continue;
                    _anteilig.Add(h); _hilfe[h] = (a, takt, -1); Gestartet++;
                    L($"player {h} sends player {a} {KiTaktik.Zahl(h, "AllyArmySharePercent")} % of his army on request");
                }
                // neue Hilfen
                var reihe = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8 };
                reihe.Sort((x, y) => (*(int*)(P(y) + FEINDWERT)).CompareTo(*(int*)(P(x) + FEINDWERT)));   // der am stärksten Bedrohte zuerst
                foreach (int a in reihe)
                {
                    if (!IstKi(a) || Team(a) == 0 || !Bedroht(a)) continue;
                    bool hatHilfe = false;
                    foreach (var kv in _hilfe) if (kv.Value.bittsteller == a) hatHilfe = true;
                    if (hatHilfe) continue;
                    int best = 0, bestHeer = -1;
                    for (int h = 1; h <= 8; h++)
                    {
                        if (h == a || !IstKi(h) || Team(h) != Team(a) || _hilfe.ContainsKey(h) || takt < _pauseBis[h]) continue;
                        byte* ph = P(h);
                        if (!KiTaktik.Schalter(h, "AllyRelief") || KiTaktik.Zahl(h, "AllyArmySharePercent") <= 0 || *(int*)(ph + MODUS) != 0 || *(int*)(ph + ANGRIFF) != 0 || *(int*)(ph + BEDROHT) != 0) continue;
                        int heer = *(int*)(ph + HEER);
                        if (heer < _minTruppen.Value || heer <= bestHeer) continue;
                        best = h; bestHeer = heer;
                    }
                    if (best == 0) continue;
                    byte* pb = P(best);
                    if (KiTaktik.Zahl(best, "AllyArmySharePercent") < 100)
                    {
                        if (!Fuehren(best, a, takt)) { _pauseBis[best] = takt + 800; continue; }
                        _anteilig.Add(best);
                    }
                    else
                    {
                        *(int*)(pb + BITTE) = a;
                        *(int*)(pb + MODUS) = 2;
                    }
                    _hilfe[best] = (a, takt, -1);
                    Gestartet++;
                    L($"player {best} helps player {a} (enemy value {*(int*)(P(a) + FEINDWERT)}, flag {*(int*)(P(a) + BEDROHT)}, attack troops {bestHeer})");
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_ai_ally_relief] " + ex); } }
        }
    }
}
