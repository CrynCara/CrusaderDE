// o_outpost_jobs – Außenposten-Wellen teilen sich nach Truppenart in Gruppen mit Aufgaben; wahlweise Anschluss an das KI-Heer.
// Idee wie UCP3 „Outpost Control“ (Krarilotus/Monsterfish; nur README/Beschreibung gelesen), eigene Umsetzung nach dem DE-Spielcode:
//   0xABB90 übergibt die volle Welle (0xACD7E) mit 0x2E2B0(KI-Objekt, Trupp, UID): Eintrag in die Wellenliste (1000 Plätze: Trupp 0x405D638,
//     UID 0x405DE08; beides liegt im Spielstand) und Zielwahl 0x2A720 → Trupp +0x64A = Zielspieler.
//   0x30B10 geht die Liste durch und ruft je Trupp 0x30620 (Aufruf 0x30B61): ab und zu nächste Mauer/nächster Graben (0xF09A0), sonst je
//     nach Trupp +0x67C: 0xB6/0xB9 = zur Burg, alles andere = irgendein Gebäude angreifen.
// Hook 0xACD7E: merkt den Abmarsch vor; im nächsten Simulationstakt wird geteilt. Jede Gruppe ist ein eigener Trupp in derselben
// Wellenliste. Hook 0x30B61: hat der Trupp eine Aufgabe, lenken wir ihn, sonst das Spiel. Ist die Aufgabe erledigt oder unmöglich, gilt
// wieder Vanilla. Die Aufgabe steht zusätzlich in Trupp +0x67C (0x4000 | Aufgabe << 8 | alter Wert): sie übersteht Speichern/Laden, und
// ohne das Plugin liest das Spiel daraus „Gebäude angreifen“. Alles deterministisch (kein eigener Zufall).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using SHCDESE.API;

namespace UcpDE
{
    internal static unsafe class AussenpostenWellen
    {
        internal static int Abmaersche, Geteilt, Gruppen, Befehle, Fertige, Angeschlossen, Gegnerwechsel, Wiedererkannt;
        internal static readonly int[] JeAufgabe = new int[10], BefehleJe = new int[10];
        internal enum Aufgabe { Vanilla, Graben, Mauer, Brand, Flanke, Lord, Feuer, Eskorte, Runde, Geraete }

        private static readonly string[] En = { "Vanilla", "moat", "wall", "burn", "flank", "lord", "fire position", "escort", "circle", "siege engines" };   // same order as Aufgabe

        private sealed class Gruppe
        {
            public int Trupp, Uid, Seit, Befehl = -100000, Phase, X, Y, K, Schritte, LaufX, LaufY, LaufSeit;
            public Aufgabe Job;
        }
        private struct Regel { public ConfigEntry<int> Anteil; public Aufgabe A, B; }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int StartFn(int trupp, int gebaeude);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LenkFn(int trupp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BefehlFn(IntPtr mgr, int trupp, int befehl, int a1, int a2, int a3);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LaufFn(IntPtr mgr, int trupp, int x, int y, int patrouille, int neu, int art);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RueckFn(IntPtr mgr, int trupp, int x, int y, int auchGeraete);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte SuchFn(IntPtr pf, int besitzer, int ziel, int x, int y, byte* mauer, int* zx, int* zy);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LordFn(IntPtr einheiten, int spieler);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ZielFn(IntPtr ki, int spieler, int trupp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ListeFn(IntPtr ki, int trupp, int uid);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RolleFn(IntPtr ki, int einheit, int rolle);
        private static StartFn _start; private static LenkFn _lenk;   // in statischen Feldern, damit die Zeiger gültig bleiben
        private static BefehlFn _befehl; private static LaufFn _lauf; private static RueckFn _rueck; private static SuchFn _such;
        private static LordFn _lord; private static ZielFn _ziel; private static ListeFn _liste; private static RolleFn _rolle;

        private static ConfigEntry<bool> _aufgaben, _naechster, _anschluss;
        private static ConfigEntry<int> _mindest, _abstand, _feuerzeit;
        private static readonly Dictionary<int, Regel> _regeln = new Dictionary<int, Regel>();          // Einheitentyp
        private static readonly Dictionary<int, Gruppe> _gruppen = new Dictionary<int, Gruppe>();      // Trupp
        private static readonly List<(int Trupp, int Uid, int Gebaeude)> _offen = new List<(int, int, int)>();
        private static int _takt = int.MaxValue, _zeilen;
        private static bool _fehler, _gelistet;
        private static int _testAnschluss = -1;
        private static byte* B => KiBurgring.B;

        internal static void Starten(IntPtr basis, long startZelle, long lenkZelle, ConfigFile cfg)
        {
            KiBurgring.Starten(basis);
            T F<T>(int rva) where T : Delegate => (T)Marshal.GetDelegateForFunctionPointer(new IntPtr((byte*)basis + rva), typeof(T));
            _befehl = F<BefehlFn>(0x11E960); _lauf = F<LaufFn>(0x11B520); _rueck = F<RueckFn>(0x11DD10); _such = F<SuchFn>(0xF09A0);
            _lord = F<LordFn>(0x187E60); _ziel = F<ZielFn>(0x2A720); _liste = F<ListeFn>(0x2E2B0); _rolle = F<RolleFn>(0x294B0);
            const string a = "OutpostWaves";
            _aufgaben = cfg.Bind(a, "Tasks", true, "Waves split into groups with tasks (per outpost in xcara.ucpde.outposts.txt: Tasks=0 or 1).");
            _naechster = cfg.Bind(a, "NextEnemy", true, "When the lord of the target player is dead, the wave picks the next enemy by game rule.");
            _anschluss = cfg.Bind(a, "JoinAi", false, "Waves from the outposts of an AI join its army (ranged units as cover, the rest into the main army) instead of attacking alone; siege engines stay (per outpost: Join=0 or 1).");
            _mindest = cfg.Bind(a, "MinGroup", 3, new ConfigDescription("Smallest group that is split off.", new AcceptableValueRange<int>(1, 20)));
            _abstand = cfg.Bind(a, "FireDistance", 14, new ConfigDescription("Firing position of the shooters: tiles in front of the outermost fortification.", new AcceptableValueRange<int>(6, 30)));
            _feuerzeit = cfg.Bind(a, "FireTime", 2400, new ConfigDescription("The shooters hold their firing position for this many ticks, then they join the attack.", new AcceptableValueRange<int>(0, 40000)));
            void R(int typ, string name, int anteil, Aufgabe x, Aufgabe y) =>
                _regeln[typ] = new Regel { A = x, B = y, Anteil = cfg.Bind(a, "Share_" + name, anteil, new ConfigDescription("Percent of the troop for task " + En[(int)x] + "; the rest: " + En[(int)y] + " (Vanilla = as in the game).", new AcceptableValueRange<int>(0, 100))) };
            R(71, "Slaves", 50, Aufgabe.Graben, Aufgabe.Brand);
            R(24, "Spearmen", 40, Aufgabe.Graben, Aufgabe.Eskorte);
            R(26, "Macemen", 40, Aufgabe.Flanke, Aufgabe.Vanilla);
            R(27, "Swordsmen", 60, Aufgabe.Mauer, Aufgabe.Eskorte);
            R(75, "ArabSwordsmen", 60, Aufgabe.Mauer, Aufgabe.Eskorte);
            R(28, "Knights", 50, Aufgabe.Lord, Aufgabe.Runde);
            R(22, "Archers", 60, Aufgabe.Feuer, Aufgabe.Eskorte);
            R(23, "Crossbowmen", 100, Aufgabe.Feuer, Aufgabe.Vanilla);
            R(70, "ArabArchers", 60, Aufgabe.Feuer, Aufgabe.Eskorte);
            R(72, "Slingers", 40, Aufgabe.Flanke, Aufgabe.Feuer);
            R(74, "HorseArchers", 70, Aufgabe.Runde, Aufgabe.Flanke);
            R(76, "FireThrowers", 50, Aufgabe.Brand, Aufgabe.Eskorte);
            R(82, "Skirmishers", 60, Aufgabe.Feuer, Aufgabe.Eskorte);
            R(78, "CamelLancers", 50, Aufgabe.Flanke, Aufgabe.Vanilla);
            SimTakt.Anmelden("aussenpostenwellen", Takt, "o_outpost_jobs");
            _start = Abmarsch; _lenk = Lenken;
            *(long*)lenkZelle = Marshal.GetFunctionPointerForDelegate(_lenk).ToInt64();
            *(long*)startZelle = Marshal.GetFunctionPointerForDelegate(_start).ToInt64();
        }

        internal static void TestAnschluss(int wert) => _testAnschluss = wert;   // Abnahmetest: 0/1, -1 = Einstellung
        internal static string Stand()
        {
            var l = new List<string>();
            foreach (var g in _gruppen.Values) l.Add($"T{g.Trupp} {g.Job} phase {g.Phase} target {g.X},{g.Y}");
            return $"departures {Abmaersche}, split {Geteilt}, new troop groups {Gruppen}, orders {Befehle} (moat,wall,burn,flank,lord,fire,escort,circle: {string.Join(",", new ArraySegment<int>(BefehleJe, 1, 8))}), done {Fertige}, joined {Angeschlossen}; {string.Join(" | ", l)}";
        }

        private static void Log(string s) { if (_zeilen++ < 200) Plugin.Log.LogInfo("[o_outpost_jobs] " + s); }
        private static void Fehler(Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_outpost_jobs] " + ex); } }
        private static byte* G(int nr) => B + KiBurgring.GEB + (long)nr * 0x32C;
        private static int Uid(int t) => *(int*)(KiBurgring.Trupp(t) + 0x34);
        private static int Ziel(int t) => *(short*)(KiBurgring.Trupp(t) + 0x64A);
        private static IntPtr Mgr => new IntPtr(B + KiBurgring.TRUPP);
        private static IntPtr Ki => new IntPtr(B + 0x404C950);
        private static bool LordLebt(int q) => q >= 1 && q <= 8 && _lord(new IntPtr(B + KiBurgring.EIN), q) != 0;
        private static int X(int i) => *(short*)(KiBurgring.Einheit(i) + 0x71C);
        private static int Y(int i) => *(short*)(KiBurgring.Einheit(i) + 0x71E);
        private static int Weit(int x, int y, int x2, int y2) => Math.Max(Math.Abs(x - x2), Math.Abs(y - y2));

        // steht der Trupp in der Wellenliste?
        private static bool Registriert(int t)
        {
            for (int i = 0; i < 1000; i++)
                if (*(short*)(B + 0x405D638 + i * 2) == t && *(int*)(B + 0x405DE08 + i * 4) == Uid(t)) return true;
            return false;
        }

        // ---------------------------------------------------------------- Abmarsch (Hook 0xACD7E) und Teilen (Simulationstakt)
        private static int Abmarsch(int trupp, int gebaeude)
        {
            try { if (trupp > 0 && trupp < 0x2800) { Abmaersche++; _offen.Add((trupp, Uid(trupp), gebaeude)); } }
            catch (Exception ex) { Fehler(ex); }
            return 0;
        }

        private static void Takt(int takt)
        {
            try
            {
                // neue Mission oder Spielstand geladen; die Aufgaben kommen dann aus Trupp +0x67C zurück
                if (takt < _takt || takt - _takt > 5) { _gruppen.Clear(); _offen.Clear(); _gelistet = false; }
                _takt = takt;
                if (!_gelistet && takt > 60) { _gelistet = true; Auflisten(); }
                if (_offen.Count > 0)
                {
                    var l = _offen.ToArray(); _offen.Clear();
                    foreach (var (t, uid, g) in l) if (Uid(t) == uid) Teilen(t, g);
                }
                if (takt % 200 == 11 && _gruppen.Count > 0)
                {
                    var weg = new List<int>();
                    foreach (var g in _gruppen.Values) if (Uid(g.Trupp) != g.Uid || KiBurgring.Anfuehrer(g.Trupp) == 0) weg.Add(g.Trupp);
                    foreach (int t in weg) _gruppen.Remove(t);
                }
            }
            catch (Exception ex) { Fehler(ex); }
        }

        // Lage aller Außenposten ins Log, als Vorlage für xcara.ucpde.outposts.txt
        private static void Auflisten()
        {
            string karte = "";
            try { karte = global::GameData.Instance?.currentMapName ?? ""; } catch { }
            int n = Math.Min(*(int*)(B + KiBurgring.GEB + 0x50), 20000), z = 0;
            for (int i = 1; i < n && z < 30; i++)
            {
                byte* g = G(i);
                int typ = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) == 0 || (typ != 106 && typ != 107 && typ != 2)) continue;
                z++;
                Plugin.Log.LogInfo($"[o_outpost_jobs] Outpost {(typ == 106 ? "European" : typ == 107 ? "Arabian" : "Bedouin")}, line for xcara.ucpde.outposts.txt: Map={karte}; X={*(short*)(g + 0x14A)}; Y={*(short*)(g + 0x14C)}; Player={*(short*)(g + 0x132)}");
            }
        }

        private static bool Geraet(int typ) => typ == 39 || typ == 40 || (typ >= 58 && typ <= 61) || typ == 77;

        private static void Teilen(int t, int gebaeude)
        {
            byte* tr = KiBurgring.Trupp(t);
            int p = *(int*)(tr + 0x2C);
            if (p < 1 || p > 8 || !Registriert(t)) return;   // Welle eines Menschen: bleibt stehen und gehorcht ihm
            var leute = KiTrupps.Mitglieder(p, t);
            if (leute.Count == 0) return;
            int an = _testAnschluss >= 0 ? _testAnschluss : Aussenposten.Wellenwert(gebaeude, true);
            if ((an < 0 ? _anschluss.Value : an > 0) && KiBurgring.IstKi(p) && LordLebt(p) && Anschliessen(p, t, leute)) return;
            int auf = Aussenposten.Wellenwert(gebaeude, false);
            if (!(auf < 0 ? _aufgaben.Value : auf > 0)) return;

            // je Truppenart den Anteil für Aufgabe A, der Rest B
            int min = _mindest.Value;
            var je = new SortedDictionary<int, List<int>>();       // Aufgabe → Einheiten
            var typen = new SortedDictionary<int, List<int>>();
            void Dazu(SortedDictionary<int, List<int>> d, int k, IEnumerable<int> l) { if (!d.TryGetValue(k, out var x)) d[k] = x = new List<int>(); x.AddRange(l); }
            foreach (int i in KiTrupps.Mitglieder(p, t)) Dazu(typen, *(short*)(KiBurgring.Einheit(i) + 0x6E6), new[] { i });
            foreach (var kv in typen)
            {
                if (Geraet(kv.Key)) { Dazu(je, (int)Aufgabe.Geraete, kv.Value); continue; }
                if (!_regeln.TryGetValue(kv.Key, out var r)) { Dazu(je, 0, kv.Value); continue; }
                int prozent = r.Anteil.Value, n = (kv.Value.Count * prozent + 50) / 100;
                if (n < min) n = prozent >= 50 ? Math.Min(min, kv.Value.Count) : 0;
                if (n > 0 && kv.Value.Count - n < min) n = kv.Value.Count;
                if (n > 0) Dazu(je, (int)r.A, kv.Value.GetRange(0, n));
                if (n < kv.Value.Count) Dazu(je, (int)r.B, kv.Value.GetRange(n, kv.Value.Count - n));
            }
            // der alte Trupp behält die Geräte, sonst die Vanilla-Gruppe, sonst die größte
            int bleibt = -1;
            if (je.ContainsKey((int)Aufgabe.Geraete)) bleibt = (int)Aufgabe.Geraete;
            else if (je.ContainsKey(0)) bleibt = 0;
            else foreach (var kv in je) if (bleibt < 0 || kv.Value.Count > je[bleibt].Count) bleibt = kv.Key;
            if (bleibt < 0) return;

            int ziel = Ziel(t), art = *(short*)(tr + 0x67C);
            short haltung = *(short*)(tr + 0x634);
            var text = new List<string>();
            foreach (var kv in je)
            {
                string s = (Aufgabe)kv.Key + " " + kv.Value.Count;
                if (kv.Key == bleibt) Zuweisen(t, (Aufgabe)kv.Key);
                else
                {
                    int neu = NeuerTrupp(p, t, kv.Value, ziel, art, haltung);
                    if (neu > 0) { Gruppen++; Zuweisen(neu, (Aufgabe)kv.Key); } else s += " (stayed together)";
                }
                text.Add(s);
            }
            if (je.Count > 1) Geteilt++;
            Log($"Outpost {gebaeude}, player {p} -> target {ziel}: {string.Join(", ", text)}");
        }

        private static int NeuerTrupp(int p, int alt, List<int> leute, int ziel, int art, short haltung)
        {
            var api = GameTribeManagerAPI.Instance;
            int t = (int)api.Create(p);
            if (t <= 0 || t >= 0x2800) return 0;
            foreach (int i in leute) { api.UnassignUnit(alt, i); api.AssignUnit(t, i); }
            byte* tr = KiBurgring.Trupp(t);
            *(short*)(tr + 0x634) = haltung;
            *(short*)(tr + 0x67C) = (short)art;
            _liste(Ki, t, Uid(t));
            if (!Registriert(t)) { foreach (int i in leute) { api.UnassignUnit(t, i); api.AssignUnit(alt, i); } return 0; }   // Liste voll
            *(short*)(tr + 0x64A) = (short)ziel;
            return t;
        }

        private static void Zuweisen(int t, Aufgabe job)
        {
            JeAufgabe[(int)job]++;
            if (job == Aufgabe.Vanilla) return;
            _gruppen[t] = new Gruppe { Trupp = t, Uid = Uid(t), Job = job, Seit = _takt };
            byte* w = KiBurgring.Trupp(t) + 0x67C;
            if (job != Aufgabe.Geraete) *(short*)w = (short)(0x4000 | ((int)job << 8) | (*(short*)w & 0xFF));   // Geräte lenkt das Spiel: Wert bleibt
        }

        // Fernkämpfer in die Deckung (Rolle 17, Slot 186), Nahkämpfer ins Hauptheer (Rolle 20, Slots 192 ff.); das Spiel (0x294B0) wählt den Trupp
        private static bool Anschliessen(int p, int t, List<int> leute)
        {
            if (*(int*)(KiBurgring.Spieler(p) + 0x2300) == 0) return false;
            int n = 0;
            foreach (int i in leute)
            {
                int typ = *(short*)(KiBurgring.Einheit(i) + 0x6E6);
                if (!KiTrupps.Kaempfer(typ)) continue;
                GameTribeManagerAPI.Instance.UnassignUnit(t, i);
                _rolle(Ki, i, KiBurgring.Fern(typ) || typ == 82 ? 17 : 20);
                n++;
            }
            Angeschlossen += n;
            if (n > 0) Log($"Player {p}: {n} men from the wave into the AI army.");
            return n == leute.Count;   // Geräte bleiben beim alten Trupp
        }

        // ---------------------------------------------------------------- Lenken (Hook 0x30B61): 1 = wir haben entschieden, 0 = Spiel (0x30620)
        private static int Lenken(int t)
        {
            try
            {
                if (t <= 0 || t >= 0x2800) return 0;
                byte* tr = KiBurgring.Trupp(t);
                int p = *(int*)(tr + 0x2C), a = KiBurgring.Anfuehrer(t), q = Ziel(t);
                if (p < 1 || p > 8 || a == 0) return 0;
                if (_naechster.Value && q >= 1 && q <= 8 && !LordLebt(q))
                {
                    _ziel(Ki, p, t);
                    if (Ziel(t) != q && LordLebt(Ziel(t)))
                    {
                        Gegnerwechsel++;
                        *(short*)(tr + 0x64C) = 0;
                        Log($"Troop group {t} player {p}: target {q} is defeated, now {Ziel(t)}");
                    }
                    q = Ziel(t);
                }
                if (!_gruppen.TryGetValue(t, out var g) || g.Uid != Uid(t))
                {
                    int w = *(short*)(tr + 0x67C);
                    if ((w & 0x4000) == 0) return 0;
                    int job = (w >> 8) & 0x3F;
                    if (job < 1 || job > 8) return 0;
                    _gruppen[t] = g = new Gruppe { Trupp = t, Uid = Uid(t), Job = (Aufgabe)job, Seit = _takt };   // nach dem Laden
                    Wiedererkannt++;
                }
                if (g.Job == Aufgabe.Geraete || !KiBurgring.IstFeind(p, q)) return 0;
                switch (g.Job)
                {
                    case Aufgabe.Graben: case Aufgabe.Mauer: return Sturm(g, p, q, a, tr);
                    case Aufgabe.Brand: return Brand(g, p, q, a, tr);
                    case Aufgabe.Flanke: case Aufgabe.Lord: return Flanke(g, p, q, a, tr);
                    case Aufgabe.Feuer: return Feuer(g, p, q, a, tr);
                    case Aufgabe.Eskorte: return Eskorte(g, p, q, a, tr);
                    case Aufgabe.Runde: return Runde(g, p, q, a, tr);
                }
                return 0;
            }
            catch (Exception ex) { Fehler(ex); return 0; }
        }

        // Aufgabe beendet: ab jetzt Spielregel
        private static int Fertig(Gruppe g, byte* tr)
        {
            Fertige++;
            _gruppen.Remove(g.Trupp);
            *(short*)(tr + 0x67C) = (short)(*(short*)(tr + 0x67C) & 0xFF);
            if (g.Job == Aufgabe.Feuer) *(short*)(tr + 0x634) = 2;
            return 0;
        }

        private static int Gegeben(Gruppe g) { Befehle++; BefehleJe[(int)g.Job]++; g.Befehl = _takt; return 1; }

        // wie 0x2DC30: mehr als zehn Mann des Trupps sind schon an Graben, Mauer oder Gebäude
        private static bool Beschaeftigt(byte* tr) => *(short*)(tr + 0x614) > 10 || *(short*)(tr + 0x616) > 10 || *(short*)(tr + 0x61A) > 10;

        private static int Lord(int q) { int i = *(short*)(B + 0x366C210 + 0x3A37E0 + q * 2); return i > 0 && i < 0x4000 && LordLebt(q) ? i : 0; }
        private static bool BurgOffen(int p, int q, int a) { int l = Lord(q); return l != 0 && KiBurgring.Erreichbar(p, X(a), Y(a), X(l), Y(l)); }

        // Graben füllen (Befehl 7) oder Mauer brechen (Befehl 35), Ziel aus der Spielsuche 0xF09A0 (erste feindliche Mauer- oder Grabenkachel
        // vom Anführer aus). Ist der Lord schon erreichbar oder nichts (mehr) im Weg, greift die Gruppe wie im Spiel an.
        private static int Sturm(Gruppe g, int p, int q, int a, byte* tr)
        {
            if (_takt - g.Befehl < 240 || (Beschaeftigt(tr) && _takt - g.Befehl < 1600)) return 1;
            if (BurgOffen(p, q, a)) return Fertig(g, tr);
            byte mauer = 0; int x = 0, y = 0;
            bool da = _such(new IntPtr(B + 0x60AD660), p, q, X(a), Y(a), &mauer, &x, &y) != 0;
            if (!da || (uint)y > 799 || (uint)x > 799) return Fertig(g, tr);
            if (g.Job == Aufgabe.Graben)
            {
                if (mauer != 0) return Fertig(g, tr);
                _befehl(Mgr, g.Trupp, 7, x, y, 1000);
            }
            else
            {
                if (mauer == 0)   // erst muss der Graben zu: warten, solange Grabenfüller da sind
                {
                    if (_takt - g.Seit > 4800 || Nachbargruppe(g, p, q, a, false) == null) return Fertig(g, tr);
                    g.Befehl = _takt;
                    return 1;
                }
                _befehl(Mgr, g.Trupp, 35, *(int*)(B + 0x402FF2C + y * 12) + x, 0, 0);
            }
            g.X = x; g.Y = y;
            return Gegeben(g);
        }

        // nächstes erreichbares Gebäude (keine Befestigung, kein Bergfried); steht das alte noch, bleibt es dabei
        private static int Brand(Gruppe g, int p, int q, int a, byte* tr)
        {
            int alt = *(short*)(tr + 0x64C);
            if (alt > 0 && _takt - g.Befehl < 1600 && *(short*)(G(alt) + 0x12C) == 2 && *(int*)(G(alt) + 0x134) == *(int*)(tr + 0x650)) return 1;
            if (_takt - g.Befehl < 160) return 1;
            int n = Math.Min(*(int*)(B + KiBurgring.GEB + 0x50), 20000), best = 0, ab = int.MaxValue, ax = X(a), ay = Y(a);
            for (int i = 1; i < n; i++)
            {
                byte* h = G(i);
                int typ = *(short*)(h + 0x12E);
                if (*(short*)(h + 0x12C) != 2 || *(short*)(h + 0x132) != q || (typ >= 40 && typ <= 49) || typ == 55 || typ == 60 || typ == 61 || (typ >= 71 && typ <= 78)) continue;
                int d = Weit(ax, ay, *(short*)(h + 0x14A), *(short*)(h + 0x14C));
                if (d >= ab || !KiBurgring.Erreichbar(p, ax, ay, *(short*)(h + 0x15A), *(short*)(h + 0x15C))) continue;
                ab = d; best = i;
            }
            if (best == 0) { g.Befehl = int.MinValue / 2; *(short*)(tr + 0x64C) = 0; return 0; }   // nichts erreichbar: Spielregel
            byte* z = G(best);
            *(short*)(tr + 0x64C) = (short)best; *(int*)(tr + 0x650) = *(int*)(z + 0x134);
            g.X = *(short*)(z + 0x14A); g.Y = *(short*)(z + 0x14C);
            _befehl(Mgr, g.Trupp, 9, best, *(int*)(z + 0x134), 0);
            return Gegeben(g);
        }

        private static int Mod16(int k) => ((k % 16) + 16) % 16;
        private static int Richtung(KiBurgring.Burg b, int x, int y) => Mod16((int)Math.Round(Math.Atan2(y - b.Ky, x - b.Kx) * 8 / Math.PI));

        private static bool Marsch(Gruppe g, int x, int y)
        {
            if (_lauf(Mgr, g.Trupp, x, y, 0, 0, 0) == 0) return false;
            g.X = x; g.Y = y; g.LaufSeit = _takt; g.LaufX = -1;
            Gegeben(g);
            return true;
        }

        // 0 = unterwegs, 1 = da, 2 = 400 Takte auf der Stelle oder zu lange unterwegs
        private static int Ankunft(Gruppe g, int a, int nah)
        {
            int x = X(a), y = Y(a);
            if (Weit(x, y, g.X, g.Y) <= nah) return 1;
            if (x != g.LaufX || y != g.LaufY) { g.LaufX = x; g.LaufY = y; g.LaufSeit = _takt; }
            return _takt - g.LaufSeit > 400 || _takt - g.Befehl > 6000 ? 2 : 0;
        }

        // erst eine Vierteldrehung um die Burg (je nach Truppnummer links oder rechts herum), dann Angriff; Aufgabe Lord: danach den Lord jagen
        private static int Flanke(Gruppe g, int p, int q, int a, byte* tr)
        {
            if (g.Phase == 0)
            {
                var b = KiBurgring.Lesen(q, _takt);
                if (b == null) return Fertig(g, tr);
                int k = Richtung(b, X(a), Y(a)), s = (g.Uid & 1) == 0 ? 1 : -1;
                g.Phase = 2;
                foreach (int d in new[] { 4 * s, -4 * s, 3 * s, -3 * s, 5 * s, -5 * s })
                    if (KiBurgring.Punkt(p, b, Mod16(k + d), 16, 0, X(a), Y(a), out int x, out int y, out _) && Marsch(g, x, y)) { g.Phase = 1; return 1; }
            }
            if (g.Phase == 1)
            {
                if (Ankunft(g, a, 8) == 0) return 1;
                g.Phase = 2;
            }
            if (g.Job == Aufgabe.Flanke) return Fertig(g, tr);
            int l = Lord(q);
            if (l == 0 || !BurgOffen(p, q, a)) return 0;   // Spielregel, bis er erreichbar ist
            if (_takt - g.Befehl < 160) return 1;
            g.X = X(l); g.Y = Y(l);
            _befehl(Mgr, g.Trupp, 4, l, *(int*)(KiBurgring.Einheit(l) + 0x6F0), 0);
            return Gegeben(g);
        }

        // Feuerstellung vor der Burg auf der Anmarschseite, dort stehen bleiben (Haltung 0) und schießen; nach FeuerZeit Angriff wie im Spiel
        private static int Feuer(Gruppe g, int p, int q, int a, byte* tr)
        {
            if (g.Phase == 0)
            {
                var b = KiBurgring.Lesen(q, _takt);
                if (b == null) return Fertig(g, tr);
                int k = Richtung(b, X(a), Y(a));
                foreach (int d in new[] { 0, 1, -1, 2, -2, 3, -3 })
                    if (KiBurgring.Punkt(p, b, Mod16(k + d), _abstand.Value, 0, X(a), Y(a), out int x, out int y, out _) && Marsch(g, x, y)) { g.Phase = 1; return 1; }
                return Fertig(g, tr);
            }
            if (g.Phase == 1)
            {
                if (Ankunft(g, a, 6) == 0) return 1;
                g.Phase = 2; g.Seit = _takt;
                *(short*)(tr + 0x634) = 0;
            }
            return _takt - g.Seit < _feuerzeit.Value ? 1 : Fertig(g, tr);
        }

        // nächste Gruppe desselben Spielers mit gleichem Ziel: Grabenfüller, mit „geleit“ auch Mauerbrecher und Geräte (die mit Vorrang)
        private static Gruppe Nachbargruppe(Gruppe g, int p, int q, int a, bool geleit)
        {
            Gruppe best = null; int ab = int.MaxValue;
            foreach (var h in _gruppen.Values)
            {
                if (h == g || !(h.Job == Aufgabe.Graben || (geleit && (h.Job == Aufgabe.Mauer || h.Job == Aufgabe.Geraete)))) continue;
                int l = KiBurgring.Anfuehrer(h.Trupp);
                if (Uid(h.Trupp) != h.Uid || l == 0 || *(int*)(KiBurgring.Trupp(h.Trupp) + 0x2C) != p || Ziel(h.Trupp) != q) continue;
                int d = Weit(X(a), Y(a), X(l), Y(l)) - (h.Job == Aufgabe.Geraete ? 30 : 0);
                if (d < ab || (d == ab && h.Trupp < best.Trupp)) { ab = d; best = h; }
            }
            return best;
        }

        // Geleit: 0x11DD10 lässt den Trupp zum Anführer der anderen Gruppe nachrücken, solange bei uns niemand kämpft
        private static int Eskorte(Gruppe g, int p, int q, int a, byte* tr)
        {
            var h = Nachbargruppe(g, p, q, a, true);
            if (h == null) return Fertig(g, tr);
            if (_takt - g.Befehl < 80) return 1;
            int l = KiBurgring.Anfuehrer(h.Trupp);
            if (Weit(X(a), Y(a), X(l), Y(l)) <= 6) return 1;
            g.X = X(l); g.Y = Y(l);
            _rueck(Mgr, g.Trupp, g.X, g.Y, 1);
            return Gegeben(g);
        }

        // zwei Runden um die Burg (je 8 Punkte), dann Angriff
        private static int Runde(Gruppe g, int p, int q, int a, byte* tr)
        {
            if (g.Phase == 1 && Ankunft(g, a, 8) == 0) return 1;
            var b = KiBurgring.Lesen(q, _takt);
            if (b == null) return Fertig(g, tr);
            if (g.Phase == 0) g.K = Richtung(b, X(a), Y(a));
            g.Phase = 1;
            while (g.Schritte < 16)
            {
                g.K = Mod16(g.K + 2); g.Schritte++;
                if (KiBurgring.Punkt(p, b, g.K, 16, 0, X(a), Y(a), out int x, out int y, out _) && Weit(x, y, X(a), Y(a)) > 8 && Marsch(g, x, y)) return 1;
            }
            return Fertig(g, tr);
        }
    }
}
