// Dynamische Ochsenjoche der KI (Funktion ai_ox_tethers_dynamic).
//
// Vanilla (CrusaderDE.dll 0x2DD30) beantwortet "braucht diese KI ein weiteres Joch?" mit höchstens 10 Jochen je Spieler und
// zählt je Steinbruch nur die 3 Einträge seiner festen Liste. Hier rechnet C# die Antwort in jedem Simulationstakt vorab aus;
// der Hook an 0x2DD30 (patches.json) liest sie nur noch ab.
//
// Joche zählen: über den Verweis im Joch selbst (+0x32C). Die Liste im Steinbruch muss nicht gepflegt werden: außer der
// ersetzten Funktion und den beiden Bauroutinen, die hineinschreiben, wurde im Kern kein Zugriff darauf gefunden.
//
// Grenze je KI: das Größere aus MindestObergrenze und Steinbrüche × JocheJeSteinbruchGesamt, nie über MaxJoche.
// Verliert die KI einen Steinbruch, entfernt das Spiel dessen eigene Joche selbst. Liegt sie danach noch über der Grenze,
// werden die überzähligen Joche abgerissen, die dem verlorenen Bruch am nächsten stehen (ohne Rücksicht auf Gegner), mit
// derselben Spielfunktion 0xC4290, die auch verwaiste Joche entfernt.
//
// Übergabe an den Hook, 16 ints, Adresse steht im Datenblock OXT (0 = noch nichts da, Vanilla):
//   [0]     freie Gebäudeplätze zum Rechenzeitpunkt; weicht der Wert beim Aufruf ab, ist die Antwort veraltet → "nein"
//   [1..8]  je Spieler: 0 = Vanilla, -1 = kein Joch, >0 = Joch für diesen Steinbruch (der Hook setzt nach Gebrauch -1)
//   [9]     vom Hook gezählt: veraltete Antworten
//
// Werte je KI: lordjson-Block "aictactics", Felder wie beim Modul ai-ox-tethers (nur dessen Anleitung gelesen):
//   AIOxTethers_Logic (0 = Vanilla entscheidet, 1 = diese Rechnung), AIOxTethers_DisableInitialOxTether (1 = kein Joch gleich mit dem
//   Steinbruch), AIOxTethers_MaxOxTethers, AIOxTethers_DynamicMaxOxTethers (× Steinbrüche, hebt MindestObergrenze auf),
//   AIOxTethers_MinimumOxTethersPerQuarry, AIOxTethers_MaximumOxTethersPerQuarry, AIOxTethers_ThresholdStoneLoad. Fehlt ein Feld: [Ochsenjoche].
// Das Joch gleich mit dem Steinbruch setzt 0x51270; der Hook an 0x51402 überspringt es, wenn im Datenblock OXTSTART Byte p ≠ 0 ist.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Ochsenjoche
    {
        private const string Marke = "[ai_ox_tethers_dynamic]";

        // Spieldaten DE 2.8.0.2
        private const long Gebaeudetabelle = 0x64CCBB0;
        private const long KiMerker = 0x8574C44;
        private const int Satzlaenge = 0x32C;
        private const int KopfAnzahl = 0x50, KopfFreiePlaetze = 0x54;
        private const int FeldZustand = 0x12C, FeldTyp = 0x12E, FeldBesitzer = 0x132;
        private const int FeldLagerNummer = 0x1EE, FeldLagerSteine = 0x18C, FeldJochZiel = 0x32C;
        private const int TypJoch = 4, TypSteinbruch = 20;
        private const int FeldLageX = 0x14A, FeldLageY = 0x14C, FeldKennung = 0x134, FeldVerbund = 0x304;
        private const int ZustandFrei = 0, ZustandAbriss = 3;
        private const long AbrissFunktion = 0xC4290, AbrissMerkmal = 0xC42AA;
        private const int TaktLuecke = 100;         // größerer Sprung = anderer Spielstand, Gemerktes verwerfen

        private const int Spieler = 8;
        private const int NummernGrenze = 0x8000;   // Gebäudenummern sind im Spiel short
        private const int AntwortVanilla = 0, AntwortNein = -1;
        private const int TabellenInts = 16, StelleVeraltet = 9;
        private const int LogGrenze = 200;

        internal static int Entscheidungen;   // berechnete Antworten (je KI-Spieler und Takt)
        internal static int JaWechsel;        // Antwort wechselt auf "neues Joch" (auch: für einen anderen Steinbruch)
        internal static int Abgerissen;       // nach Verlust eines Steinbruchs entfernte Joche
        internal static Action<int> Entferner;   // Gebäudenummer abreißen; null = Spielfunktion nicht erkannt

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void GebaeudeEntfernen(IntPtr tabelle, int nummer);

        private struct Bruch { public int Nummer, Besitzer, Kennung, X, Y; }

        private static byte* _modul;
        private static int* _tabelle;
        private static ConfigEntry<int> _mindestGrenze, _maxGesamt, _jeBruchGesamt, _minJeBruch, _maxJeBruch, _schwelle;
        private static ConfigEntry<bool> _loggen, _ohneErstes;
        private sealed class Regel { public bool Vanilla; public int Max, Mindest, JeBruch, MinJe, MaxJe, Schwelle; }
        private static readonly Regel[] _regel = new Regel[Spieler + 1];
        private static byte* _startSperre;
        private static int _regelTakt;
        private static int _logZeilen;
        private static bool _fehlerGemeldet;
        private static int _letzterTakt;
        private static List<Bruch> _bekannt = new List<Bruch>(), _verloren = new List<Bruch>();

        // Arbeitsspeicher, nur im Simulations-Thread benutzt
        private static readonly int[] _jocheAmBruch = new int[NummernGrenze];
        private static readonly int[] _brueche = new int[NummernGrenze];
        private static readonly int[] _jocheGesamt = new int[Spieler + 1];
        private static readonly int[] _zuletzt = new int[Spieler + 1];
        private static readonly bool[] _istKi = new bool[Spieler + 1];

        internal static void Starten(IntPtr basis, long tabZeigerAdr, long startSperreAdr, ConfigFile cfg)
        {
            foreach (string f in new[] { "Logic", "DisableInitialOxTether", "MaxOxTethers", "DynamicMaxOxTethers", "MinimumOxTethersPerQuarry", "MaximumOxTethersPerQuarry", "ThresholdStoneLoad" })
                KiTaktik.Bekannt.Add("AIOxTethers_" + f);
            KiBurgring.Starten(basis);
            _startSperre = (byte*)startSperreAdr;
            _maxGesamt = Zahl(cfg, "MaxTethers", 100, 1000, "Maximum number of ox tethers per AI.");
            _mindestGrenze = Zahl(cfg, "MinUpperLimit", 9, 1000,
                "An AI may have this many tethers even with few quarries (MaxPerQuarry still applies).");
            _jeBruchGesamt = Zahl(cfg, "TethersPerQuarryTotal", 3, 50,
                "Otherwise at most quarries x this value in total; the larger of the two values applies.");
            _minJeBruch = Zahl(cfg, "MinPerQuarry", 1, 50, "Each quarry gets this many tethers first.");
            _maxJeBruch = Zahl(cfg, "MaxPerQuarry", 6, 50, "Maximum number of tethers at one quarry.");
            _schwelle = Zahl(cfg, "StoneLoadThreshold", 20, 10000,
                "Another tether when stones in stock per tether are above this value (vanilla: 20).");
            _loggen = cfg.Bind("OxTethers", "DecisionLog", false, "Log switches to 'new tether' (max 200 lines).");

            _ohneErstes = cfg.Bind("OxTethers", "NoFirstTether", false, "The AI does not place a tether right away with a new quarry; it appears only by the rules above.");

            _modul = (byte*)basis.ToPointer();
            _tabelle = (int*)Marshal.AllocHGlobal(TabellenInts * sizeof(int));
            for (int i = 0; i < TabellenInts; i++)
                _tabelle[i] = 0;
            *(long*)tabZeigerAdr = (long)_tabelle;

            Entferner = AbrissVorbereiten(basis);

            // Ohne APIShared läuft der Takt nie, die Tabelle bleibt 0 und der Hook lässt Vanilla entscheiden.
            SimTakt.Anmelden("ochsenjoche", ImTakt, "ai_ox_tethers_dynamic");
        }

        private static ConfigEntry<int> Zahl(ConfigFile cfg, string name, int vorgabe, int hoechstens, string text)
            => cfg.Bind("OxTethers", name, vorgabe, new ConfigDescription(text, new AcceptableValueRange<int>(0, hoechstens)));

        // Nur aufrufen, wenn an der erwarteten Stelle der erwartete Befehl steht (mov r14d,3: Zustand "wird entfernt")
        private static Action<int> AbrissVorbereiten(IntPtr basis)
        {
            byte[] erwartet = { 0x41, 0xBE, 0x03, 0x00, 0x00, 0x00 };
            for (int i = 0; i < erwartet.Length; i++)
                if (_modul[AbrissMerkmal + i] != erwartet[i])
                {
                    Plugin.Log.LogWarning($"{Marke} demolish function not recognized - surplus tethers stay.");
                    return null;
                }
            var spiel = Marshal.GetDelegateForFunctionPointer<GebaeudeEntfernen>(new IntPtr(basis.ToInt64() + AbrissFunktion));
            var tabelle = new IntPtr(basis.ToInt64() + Gebaeudetabelle);
            return nummer => spiel(tabelle, nummer);
        }

        private static void ImTakt(int takt)
        {
            try
            {
                int luecke = unchecked(takt - _letzterTakt);
                if (luecke <= 0 || luecke > TaktLuecke)
                    _bekannt.Clear();
                _letzterTakt = takt;
                KiTaktik.Takt(takt);
                if (luecke <= 0 || _regel[1] == null || unchecked(takt - _regelTakt) >= 40 || takt < _regelTakt)
                {
                    _regelTakt = takt;
                    RegelnLesen();
                }
                Rechnen();
            }
            catch (Exception e)
            {
                for (int p = 1; p <= Spieler; p++)
                    _tabelle[p] = AntwortVanilla;
                if (!_fehlerGemeldet)
                {
                    _fehlerGemeldet = true;
                    Plugin.Log.LogError($"{Marke} calculation failed, vanilla decides: {e}");
                }
            }
        }

        private static void RegelnLesen()
        {
            for (int p = 1; p <= Spieler; p++)
            {
                var b = KiBurgring.IstKi(p) ? KiTaktik.Block(p) : null;
                int Wert(string feld, int sonst) => b != null && b.TryGetValue("AIOxTethers_" + feld, out string w) && int.TryParse(w, out int n) && n >= 0 ? n : sonst;
                bool eigeneGrenze = Wert("DynamicMaxOxTethers", -1) >= 0;
                _regel[p] = new Regel
                {
                    Vanilla = Wert("Logic", 1) == 0,
                    Max = Wert("MaxOxTethers", _maxGesamt.Value),
                    Mindest = eigeneGrenze ? 0 : _mindestGrenze.Value,
                    JeBruch = Wert("DynamicMaxOxTethers", _jeBruchGesamt.Value),
                    MinJe = Wert("MinimumOxTethersPerQuarry", _minJeBruch.Value),
                    MaxJe = Wert("MaximumOxTethersPerQuarry", _maxJeBruch.Value),
                    Schwelle = Wert("ThresholdStoneLoad", _schwelle.Value)
                };
                _startSperre[p] = (byte)(KiBurgring.IstKi(p) && Wert("DisableInitialOxTether", _ohneErstes.Value ? 1 : 0) == 1 ? 1 : 0);
            }
        }

        // für die Abnahme: letzte Antwort (0 = Vanilla, -1 = kein Joch, > 0 = Joch für diesen Bruch) und geltende Regel
        internal static string Auskunft(int p) => _tabelle == null || _regel[p] == null ? "-" :
            $"{_zuletzt[p]}|{(_regel[p].Vanilla ? 0 : 1)}|{_regel[p].Max}|{_regel[p].JeBruch}|{_regel[p].MinJe}|{_regel[p].MaxJe}|{_regel[p].Schwelle}|{_startSperre[p]}|{_jocheGesamt[p]}";

        private static byte* Gebaeude(int nummer) => _modul + Gebaeudetabelle + (long)nummer * Satzlaenge;

        private static short Wort(byte* satz, int feld) => *(short*)(satz + feld);

        private static bool Steht(byte* satz)
        {
            int zustand = Wort(satz, FeldZustand);
            return zustand != ZustandFrei && zustand != ZustandAbriss;
        }

        private static void Rechnen()
        {
            bool irgendeineKi = false;
            for (int p = 1; p <= Spieler; p++)
            {
                _istKi[p] = *(int*)(_modul + KiMerker + p * 4) > 0;
                irgendeineKi |= _istKi[p];
                if (!_istKi[p])
                {
                    _tabelle[p] = AntwortVanilla;
                    _zuletzt[p] = AntwortVanilla;
                }
            }
            if (!irgendeineKi)
                return;

            int ende = Math.Min(*(int*)(Gebaeude(0) + KopfAnzahl), NummernGrenze);
            int bruchZahl = Zaehlen(ende);
            if (VerlusteFinden())
            {
                bool abgerissen = false;
                for (int p = 1; p <= Spieler; p++)
                    if (_istKi[p] && !_regel[p].Vanilla)
                        abgerissen |= Stutzen(p, bruchZahl, ende);
                if (abgerissen)
                    bruchZahl = Zaehlen(ende);
            }
            Merken(bruchZahl);

            for (int p = 1; p <= Spieler; p++)
                if (_istKi[p])
                    Ablegen(p, _regel[p].Vanilla ? AntwortVanilla : Waehlen(p, bruchZahl, ende));
            _tabelle[0] = *(int*)(Gebaeude(0) + KopfFreiePlaetze);
        }

        // ein Durchlauf über alle Gebäude: Joche je Spieler und je Steinbruch zählen, Steinbrüche merken
        private static int Zaehlen(int ende)
        {
            Array.Clear(_jocheAmBruch, 0, _jocheAmBruch.Length);
            Array.Clear(_jocheGesamt, 0, _jocheGesamt.Length);
            int bruchZahl = 0;
            for (int n = 1; n < ende; n++)
            {
                byte* satz = Gebaeude(n);
                if (!Steht(satz))
                    continue;
                int typ = Wort(satz, FeldTyp);
                if (typ != TypJoch && typ != TypSteinbruch)
                    continue;
                int besitzer = Wort(satz, FeldBesitzer);
                if (besitzer < 1 || besitzer > Spieler || !_istKi[besitzer])
                    continue;
                if (typ == TypSteinbruch)
                {
                    _brueche[bruchZahl++] = n;
                    continue;
                }
                _jocheGesamt[besitzer]++;
                int ziel = Wort(satz, FeldJochZiel);
                if (ziel > 0)
                    _jocheAmBruch[ziel]++;
            }
            return bruchZahl;
        }

        private static int Grenze(int p, int brueche)
            => (int)Math.Min(_regel[p].Max, Math.Max(_regel[p].Mindest, (long)brueche * _regel[p].JeBruch));

        // Welche der zuletzt gemerkten Steinbrüche gibt es nicht mehr?
        private static bool VerlusteFinden()
        {
            _verloren.Clear();
            foreach (Bruch alt in _bekannt)
            {
                byte* satz = Gebaeude(alt.Nummer);
                if (!Steht(satz) || Wort(satz, FeldTyp) != TypSteinbruch || Wort(satz, FeldBesitzer) != alt.Besitzer
                    || *(int*)(satz + FeldKennung) != alt.Kennung)
                    _verloren.Add(alt);
            }
            return _verloren.Count > 0;
        }

        // Lage und Kennung festhalten, solange der Bruch noch steht (ein geleerter Gebäudeplatz verrät beides nicht mehr)
        private static void Merken(int bruchZahl)
        {
            _bekannt.Clear();
            for (int i = 0; i < bruchZahl; i++)
            {
                int n = _brueche[i];
                byte* satz = Gebaeude(n);
                _bekannt.Add(new Bruch
                {
                    Nummer = n, Besitzer = Wort(satz, FeldBesitzer), Kennung = *(int*)(satz + FeldKennung),
                    X = Wort(satz, FeldLageX), Y = Wort(satz, FeldLageY)
                });
            }
        }

        // Nach einem Verlust: überzählige Joche der KI p abreißen, die nächsten am verlorenen Bruch zuerst.
        // Kein Bruch fällt dabei unter MinJeSteinbruch; die Joche des verlorenen Bruchs räumt das Spiel selbst.
        private static bool Stutzen(int p, int bruchZahl, int ende)
        {
            if (Entferner == null || !_verloren.Exists(v => v.Besitzer == p))
                return false;

            int stehende = 0, versorgt = 0;
            for (int i = 0; i < bruchZahl; i++)
                if (Wort(Gebaeude(_brueche[i]), FeldBesitzer) == p)
                {
                    stehende++;
                    versorgt += _jocheAmBruch[_brueche[i]];
                }
            int zuViel = versorgt - Grenze(p, stehende);
            if (zuViel <= 0)
                return false;

            int minimum = Math.Min(_regel[p].MinJe, _regel[p].MaxJe);
            var kandidaten = new List<KeyValuePair<long, int>>();   // Abstand², Gebäudenummer
            for (int n = 1; n < ende; n++)
            {
                byte* satz = Gebaeude(n);
                if (!Steht(satz) || Wort(satz, FeldTyp) != TypJoch || Wort(satz, FeldBesitzer) != p)
                    continue;
                int ziel = Wort(satz, FeldJochZiel);
                if (ziel <= 0 || ziel >= ende || !Steht(Gebaeude(ziel)) || Wort(Gebaeude(ziel), FeldTyp) != TypSteinbruch
                    || VerbundenMitFremdem(n, ende))
                    continue;
                long abstand = long.MaxValue;
                foreach (Bruch v in _verloren)
                    if (v.Besitzer == p)
                    {
                        long dx = Wort(satz, FeldLageX) - v.X, dy = Wort(satz, FeldLageY) - v.Y;
                        abstand = Math.Min(abstand, dx * dx + dy * dy);
                    }
                kandidaten.Add(new KeyValuePair<long, int>(abstand, n));
            }
            kandidaten.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));

            int weg = 0;
            var nummern = new List<int>();
            foreach (var k in kandidaten)
            {
                if (weg >= zuViel)
                    break;
                int ziel = Wort(Gebaeude(k.Value), FeldJochZiel);
                if (_jocheAmBruch[ziel] <= minimum || !Steht(Gebaeude(k.Value)))
                    continue;
                Entferner(k.Value);
                nummern.Add(k.Value);
                _jocheAmBruch[ziel]--;
                weg++;
            }
            Abgerissen += weg;
            if (weg > 0 && _loggen.Value && _logZeilen < LogGrenze)
            {
                _logZeilen++;
                Plugin.Log.LogInfo($"{Marke} AI {p}: quarry lost, {weg} of {zuViel} surplus tethers demolished " +
                    $"[{string.Join(", ", nummern)}] ({stehende} quarries left, limit {Grenze(p, stehende)}).");
            }
            return weg > 0;
        }

        // Das Spiel entfernt mit einem Gebäude alle, die dieselbe Verbundnummer tragen. Ein solches Joch bleibt stehen,
        // wenn dadurch etwas anderes als ein Joch mitgerissen würde.
        private static bool VerbundenMitFremdem(int joch, int ende)
        {
            int verbund = *(int*)(Gebaeude(joch) + FeldVerbund);
            if (verbund == 0)
                return false;
            for (int n = 1; n < ende; n++)
            {
                byte* satz = Gebaeude(n);
                if (n != joch && Wort(satz, FeldZustand) != ZustandFrei && *(int*)(satz + FeldVerbund) == verbund)
                    return true;
            }
            return false;
        }

        // Antwort für einen KI-Spieler: Nummer des Steinbruchs oder AntwortNein
        private static int Waehlen(int p, int bruchZahl, int ende)
        {
            int minimum = Math.Min(_regel[p].MinJe, _regel[p].MaxJe);
            int eigene = 0;
            int unterversorgt = 0, wenigste = int.MaxValue;
            int gestaut = 0, groessterStau = _regel[p].Schwelle;

            for (int i = 0; i < bruchZahl; i++)
            {
                int n = _brueche[i];
                byte* bruch = Gebaeude(n);
                if (Wort(bruch, FeldBesitzer) != p)
                    continue;
                eigene++;
                int joche = _jocheAmBruch[n];
                if (joche >= _regel[p].MaxJe)
                    continue;
                if (joche < minimum)
                {
                    if (joche < wenigste) { wenigste = joche; unterversorgt = n; }
                    continue;
                }
                int lager = Wort(bruch, FeldLagerNummer);
                if (lager <= 0 || lager >= ende)
                    continue;
                // ganzzahlig wie Vanilla; ein Bruch ohne Joch (nur bei Minimum 0 möglich) rechnet wie mit einem
                int stau = *(int*)(Gebaeude(lager) + FeldLagerSteine) / Math.Max(joche, 1);
                if (stau > groessterStau) { groessterStau = stau; gestaut = n; }
            }

            if (eigene == 0 || _jocheGesamt[p] >= Grenze(p, eigene))
                return AntwortNein;
            if (unterversorgt != 0)
                return unterversorgt;
            return gestaut != 0 ? gestaut : AntwortNein;
        }

        private static void Ablegen(int p, int antwort)
        {
            Entscheidungen++;
            if (antwort > 0 && antwort != _zuletzt[p])
            {
                JaWechsel++;
                if (_loggen.Value && _logZeilen < LogGrenze)
                {
                    _logZeilen++;
                    Plugin.Log.LogInfo($"{Marke} AI {p}: new tether for quarry {antwort} " +
                        $"(there {_jocheAmBruch[antwort]}, in total {_jocheGesamt[p]}, stale so far {_tabelle[StelleVeraltet]}).");
                }
            }
            _zuletzt[p] = antwort;
            _tabelle[p] = antwort;
        }
    }
}
