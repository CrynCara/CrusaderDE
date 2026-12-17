// ai_lord_hunt – die KI verfolgt den Lord eines menschlichen Gegners (eigener Nachbau der aic-tactics-Felder LordHunt*, nur Anleitung gelesen).
//   LordHuntRetarget: versteckt sich der Lord 200 Takte in der Burg eines Verbündeten (dessen Bergfried-Gebiet, für die KI nicht erreichbar),
//     plant die KI ihren Angriff gegen diese Burg – vor dem Abmarsch direkt, in einem laufenden Angriff nur, wenn die eigene Burg des Lords
//     leer ist (dann wird neu geplant, Zustand 1). Verlässt er sie, gilt bei der nächsten Zielwahl wieder er selbst.
//   LordHuntSplitShare: dabei greift dieser Anteil des Hauptheers die verlassene eigene Burg des Lords an (einfache Form).
//   LordHuntShare: im Angriff (Zustände 3–6) greift dieser Anteil der Truppen, die den Lord erreichen können, ihn direkt an; steht er auf
//     einem Bergfried, ruht die Jagd. Fallen alle Jäger, kommt einmal der Rest; fällt auch der, ist Schluss, bis er wieder unerreichbar war.
//   LordHuntSiege = HomeCastle: die Belagerung bleibt bei der eigenen Burg, der abgezweigte Teil geht gegen das Versteck.
//   Im Angriff gilt die Burg erst als offen, wenn eine Einheit den Lord erreicht (LORDZU, Hooks an 0xCF360/0xCF400/0x3B450 in 0x3C2E0).
//   Steht der Lord unerreichbar auf Mauer oder Turm, greifen bis zu 12 Nahkämpfer dieses Bauwerk an.
//   LordHuntBreachBuildings: nach der Bresche greift der Gebäudeanteil (BuildingParts) weiter Gebäude an.
// Nur gegen Menschen; KI-gegen-KI-Angriffe bleiben unverändert.
using System;
using System.Collections.Generic;
using SHCDESE.API;

namespace UcpDE
{
    internal static unsafe class KiLordjagd
    {
        internal static int Umgezielt, Wellen, Befehle, Geteilt;
        private static int _letzter = int.MaxValue;
        private static bool _fehler;
        private static readonly int[] _burg = new int[9], _burgSeit = new int[9], _welle = new int[9];

        private static int* _zu;   // Bit p: für Spieler p gilt die angegriffene Burg noch als geschlossen
        internal static int Zu;
        internal static void Starten(IntPtr basis, long zuZelle)
        {
            _zu = (int*)zuZelle;
            KiTrupps.Starten(basis);
            KiTaktik.Standard("LordHuntRetarget", true, "ai_lord_hunt: if a human lord hides at an ally, the AI attacks that ally's castle.");
            KiTaktik.Standard("LordHuntShare", 0, "ai_lord_hunt: this percent of the troops that can reach the lord hunt him in the attack (0 = off).", 0, 100);
            KiTaktik.Standard("LordHuntSplitShare", 50, "ai_lord_hunt: this percent of the main army attacks the lord's abandoned castle while the AI besieges his hiding place.", 0, 100);
            KiTaktik.Standard("LordHuntSiege", "HidingCastle", "ai_lord_hunt: which castle gets the full siege when the army splits: HidingCastle (hiding place) or HomeCastle (the lord's own castle).", "HidingCastle", "HomeCastle");
            KiTaktik.Standard("LordHuntBreachBuildings", false, "ai_lord_hunt: after the breach, the building share (BuildingParts) keeps attacking buildings instead of going for the lord.");
            SimTakt.Anmelden("kilordjagd", Takt, "ai_lord_hunt");
        }

        private static int Lord(int q)
        {
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
                if (*(short*)(KiBurgring.Einheit(i) + 0x6E6) == 55 && KiTrupps.Lebt(i, q)) return i;
            return 0;
        }

        private static void Takt(int takt)
        {
            if (takt < _letzter) { Array.Clear(_burg, 0, 9); Array.Clear(_burgSeit, 0, 9); Array.Clear(_welle, 0, 9); }
            _letzter = takt;
            KiTaktik.Takt(takt);
            if (takt % 40 != 17) return;
            try
            {
                for (int p = 1; p <= 8; p++) if (KiBurgring.IstKi(p)) { Spieler(p, takt); Geschlossen(p); }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_lord_hunt] " + ex); } }
        }

        private static void Spieler(int p, int takt)
        {
            byte* s = KiBurgring.Spieler(p);
            int z = *(int*)(s + 0x2BA4), q = *(int*)(s + 0x2BD8), mensch = q;
            if (_burg[p] > 0 && q == _burg[p]) mensch = Besitzer(p, q);
            if (*(int*)(s + 0x384C) != 0 || !KiBurgring.IstFeind(p, mensch) || KiBurgring.IstKi(mensch)) { Ende(p); return; }
            int lord = Lord(mensch);
            if (lord == 0) { Ende(p); return; }
            byte* l = KiBurgring.Einheit(lord);
            int lx = *(short*)(l + 0x71C), ly = *(short*)(l + 0x71E);

            if (KiTaktik.Schalter(p, "LordHuntRetarget"))
            {
                int burg = Versteck(p, mensch, lx, ly);
                if (burg != _versteck[p]) { _versteck[p] = burg; _burgSeit[p] = takt; }
                bool heim = HatBauten(mensch) && string.Equals(KiTaktik.Text(p, "LordHuntSiege"), "HomeCastle", StringComparison.OrdinalIgnoreCase);
                if (burg > 0 && !heim && takt - _burgSeit[p] >= 200 && q != burg)
                {
                    bool leer = !HatBauten(mensch);
                    if (z <= 1 || (z <= 6 && leer))
                    {
                        _burg[p] = burg; _mensch[p] = mensch;
                        *(int*)(s + 0x2BD8) = burg;
                        if (z >= 3 && z <= 6) *(int*)(s + 0x2BA4) = 1;   // neu planen
                        Umgezielt++;
                        Plugin.Log.LogInfo($"[ai_lord_hunt] player {p}: lord of player {mensch} hides at player {burg} - attacking there.");
                    }
                }
                else if (burg == 0 && _burg[p] > 0 && z <= 1) { _burg[p] = 0; *(int*)(s + 0x2BD8) = mensch; }
            }

            if (z < 3 || z > 6) { KiTrupps.EntlasseAlle(p, "jagd"); KiTrupps.EntlasseAlle(p, "nebenangriff"); KiTrupps.EntlasseAlle(p, "jagdturm"); KiTrupps.EntlasseAlle(p, "pluendern"); if (z == 0) _welle[p] = 0; return; }
            Nebenangriff(p, mensch, takt);
            Pluendern(p, z, q, takt);
            Jagd(p, lord, lx, ly, takt);
        }
        private static readonly int[] _versteck = new int[9], _mensch = new int[9];

        private static int Besitzer(int p, int q) => _mensch[p] > 0 ? _mensch[p] : q;
        private static void Ende(int p)
        {
            *_zu &= ~(1 << p);
            _burg[p] = _mensch[p] = _versteck[p] = _welle[p] = 0;
            if (KiTrupps.Alle.Count == 0) return;
            KiTrupps.EntlasseAlle(p, "jagd"); KiTrupps.EntlasseAlle(p, "nebenangriff"); KiTrupps.EntlasseAlle(p, "jagdturm"); KiTrupps.EntlasseAlle(p, "pluendern");
        }

        // Nachbau „offen erst, wenn der Lord erreichbar ist“: Angriff (Zustände 4–6) auf einen Menschen oder sein Versteck, Lordjagd an, der Lord
        // steht auf keinem Bergfried und keine Angriffseinheit erreicht ihn → Bit setzen; das Spiel stürmt dann weiter die Mauern.
        private static void Geschlossen(int p)
        {
            byte* s = KiBurgring.Spieler(p);
            int z = *(int*)(s + 0x2BA4), q = *(int*)(s + 0x2BD8);
            if (_burg[p] > 0 && q == _burg[p]) q = Besitzer(p, q);
            bool zu = false;
            if (z >= 4 && z <= 6 && *(int*)(s + 0x384C) == 0 && KiBurgring.IstFeind(p, q) && !KiBurgring.IstKi(q) && (KiTaktik.Schalter(p, "LordHuntRetarget") || KiTaktik.Zahl(p, "LordHuntShare") > 0))
            {
                int lord = Lord(q);
                if (lord > 0)
                {
                    byte* l = KiBurgring.Einheit(lord);
                    int x = *(short*)(l + 0x71C), y = *(short*)(l + 0x71E);
                    zu = !AufBergfried(x, y) && !JagdErreicht(p, x, y) && !JemandErreicht(p, x, y);
                }
            }
            if (zu) { *_zu |= 1 << p; Zu++; } else *_zu &= ~(1 << p);
        }
        private static bool JagdErreicht(int p, int x, int y) => KiTrupps.Von(p, "jagd").Exists(a => a.Leute.Exists(i => Reicht(p, i, x, y)));

        // Verbündeter von q (nicht er selbst), in dessen Burg der Lord steckt: gleiches Wegegebiet wie dessen Bergfried, für p nicht erreichbar
        private static int Versteck(int p, int q, int lx, int ly)
        {
            if (!KiBurgring.Bergfried(p, out int px, out int py) || KiBurgring.Erreichbar(p, px, py + 6, lx, ly)) return 0;
            for (int a = 1; a <= 8; a++)
            {
                if (a == q || a == p || KiBurgring.IstFeind(q, a) || !KiBurgring.IstFeind(p, a) || !KiBurgring.Bergfried(a, out int kx, out int ky)) continue;
                if (Math.Max(Math.Abs(kx - lx), Math.Abs(ky - ly)) <= 40 && KiBurgring.Bergfried(q, out int qx, out int qy) && Math.Max(Math.Abs(qx - lx), Math.Abs(qy - ly)) > 40) return a;
            }
            return 0;
        }

        private static bool HatBauten(int q)
        {
            byte* bs = KiBurgring.B + KiBurgring.GEB;
            int n = Math.Min(*(int*)(bs + 0x50), 20000), zahl = 0;
            for (int i = 1; i < n; i++)
            {
                byte* g = bs + (long)i * 0x32C;
                int typ = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) == 2 && *(short*)(g + 0x132) == q && !(typ >= 40 && typ <= 44) && typ != 55 && !(typ >= 71 && typ <= 73)) zahl++;
            }
            return zahl > 0;
        }

        // LordHuntBreachBuildings: in Zustand 6 N von je 6+N Einheiten (BuildingParts) aus Hauptheer, Siedgedef, Vorhut und Assassinen abteilen;
        // sie greifen alle 80 Takte das nächste erreichbare Gebäude der Burg an und kehren mit dem Ende von Zustand 6 zurück
        internal static int Pluenderer;
        private static void Pluendern(int p, int z, int q, int takt)
        {
            var da = KiTrupps.Von(p, "pluendern");
            var block = KiTaktik.Block(p);
            int n = block != null && block.TryGetValue("BuildingParts", out string t) && int.TryParse(t, out int v) ? v : 0;
            if (z != 6 || n <= 0 || !KiTaktik.Schalter(p, "LordHuntBreachBuildings")) { foreach (var a in da) KiTrupps.Entlassen(a); return; }
            KiTrupps.Abteilung b;
            if (da.Count > 0) b = da[0];
            else
            {
                var l = Truppen(p, 20, 19, 13, 12);
                int zahl = l.Count * n / (6 + n);
                if (zahl < 2 || (b = KiTrupps.Abzweigen(p, l.GetRange(l.Count - zahl, zahl), "pluendern", 0)) == null) return;
                Pluenderer += zahl;
            }
            if (takt - (long)b.Befehl < 80) return;
            if (b.A > 0 && *(short*)(KiBurgring.B + KiBurgring.GEB + (long)b.A * 0x32C + 0x12C) == 2 && *(int*)(KiBurgring.B + KiBurgring.GEB + (long)b.A * 0x32C + 0x134) == b.B) return;   // Ziel steht noch
            int ziel = NaechstesBauwerk(q, b.Leute);
            if (ziel <= 0) { KiTrupps.Entlassen(b); return; }
            b.A = ziel; b.B = *(int*)(KiBurgring.B + KiBurgring.GEB + (long)ziel * 0x32C + 0x134); b.Befehl = takt;
            GameTribeManagerAPI.Instance.AttackBuilding(b.Trupp, ziel); Befehle++;
        }

        // Anteil des Hauptheers (Rolle 20) gegen die verlassene eigene Burg
        private static void Nebenangriff(int p, int mensch, int takt)
        {
            var da = KiTrupps.Von(p, "nebenangriff");
            int anteil = KiTaktik.Zahl(p, "LordHuntSplitShare");
            bool heim = _burg[p] == 0 && _versteck[p] > 0 && takt - _burgSeit[p] >= 200 && string.Equals(KiTaktik.Text(p, "LordHuntSiege"), "HomeCastle", StringComparison.OrdinalIgnoreCase);
            int gegen = heim ? _versteck[p] : mensch;   // HomeCastle: der abgezweigte Teil geht gegen das Versteck
            if ((_burg[p] == 0 && !heim) || anteil <= 0) { foreach (var a in da) KiTrupps.Entlassen(a); return; }
            KiTrupps.Abteilung t;
            if (da.Count == 0)
            {
                var l = Truppen(p, 20);
                l = l.GetRange(0, l.Count * anteil / 100);
                if (l.Count < 5 || (t = KiTrupps.Abzweigen(p, l, "nebenangriff", 0)) == null) return;
                Geteilt++;
            }
            else t = da[0];
            if (takt - (long)t.Befehl < 800) return;
            int ziel = NaechstesBauwerk(gegen, t.Leute);
            t.Befehl = takt;
            if (ziel > 0) { GameTribeManagerAPI.Instance.AttackBuilding(t.Trupp, ziel); Befehle++; }
        }

        private static int NaechstesBauwerk(int q, List<int> leute)
        {
            if (leute.Count == 0) return 0;
            byte* e = KiBurgring.Einheit(leute[0]);
            int x = *(short*)(e + 0x71C), y = *(short*)(e + 0x71E), best = 0, ab = int.MaxValue;
            byte* bs = KiBurgring.B + KiBurgring.GEB;
            int n = Math.Min(*(int*)(bs + 0x50), 20000);
            for (int i = 1; i < n; i++)
            {
                byte* g = bs + (long)i * 0x32C;
                int typ = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) != 2 || *(short*)(g + 0x132) != q || (typ >= 40 && typ <= 44) || typ == 55 || (typ >= 71 && typ <= 73)) continue;
                int d = Math.Max(Math.Abs(*(short*)(g + 0x14A) - x), Math.Abs(*(short*)(g + 0x14C) - y));
                if (d < ab) { ab = d; best = i; }
            }
            return best;
        }

        private static List<int> Truppen(int p, params int[] rollen)
        {
            var l = new List<int>();
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
            {
                byte* e = KiBurgring.Einheit(i);
                if (!KiTrupps.Lebt(i, p) || !KiTrupps.Kaempfer(*(short*)(e + 0x6E6)) || Array.IndexOf(rollen, *(short*)(e + 0xA82)) < 0) continue;
                int t = *(short*)(e + 0x930);
                if (KiTrupps.Alle.Exists(a => a.Trupp == t && a.Spieler == p)) continue;   // schon abgezweigt
                l.Add(i);
            }
            return l;
        }

        private static void Jagd(int p, int lord, int lx, int ly, int takt)
        {
            int anteil = KiTaktik.Zahl(p, "LordHuntShare");
            var da = KiTrupps.Von(p, "jagd");
            if (anteil <= 0 || AufBergfried(lx, ly)) { foreach (var a in da) KiTrupps.Entlassen(a); return; }
            if (da.Count > 0)
            {
                var a = da[0];
                foreach (int i in new List<int>(a.Leute)) if (!Reicht(p, i, lx, ly)) KiTrupps.Zurueck(a, i);
                if (a.Leute.Count == 0) { KiTrupps.Entlassen(a); _welle[p] = Math.Max(0, _welle[p] - 1); return; }   // Weg versperrt: zählt nicht als Verlust
                if (takt - (long)a.Befehl >= 80 && GameTribeManagerAPI.Instance.AttackUnit(a.Trupp, lord)) { a.Befehl = takt; Befehle++; }
                return;
            }
            if (_welle[p] >= 2) { if (!JemandErreicht(p, lx, ly)) _welle[p] = 0; return; }
            var l = Truppen(p, 20).FindAll(i => Reicht(p, i, lx, ly));
            l.AddRange(Truppen(p, 19, 18, 13, 16).FindAll(i => Reicht(p, i, lx, ly)));
            if (l.Count == 0) { Bauwerk(p, lx, ly, takt); return; }   // niemand erreicht ihn: steht er auf Mauer oder Turm, dieses Bauwerk angreifen
            KiTrupps.EntlasseAlle(p, "jagdturm");
            l.Sort((a, b) => Abstand(a, lx, ly).CompareTo(Abstand(b, lx, ly)));
            int n = _welle[p] == 0 ? (l.Count * anteil + 99) / 100 : l.Count;
            var t = KiTrupps.Abzweigen(p, l.GetRange(0, Math.Min(n, l.Count)), "jagd", _welle[p]);
            if (t == null) return;
            _welle[p]++; Wellen++;
            t.Befehl = takt;
            GameTribeManagerAPI.Instance.AttackUnit(t.Trupp, lord);
            Befehle++;
        }

        // Lord auf Mauer, Tor oder Turm: bis zu 12 Nahkämpfer des Hauptheers greifen das Bauwerk unter ihm an
        private static void Bauwerk(int p, int lx, int ly, int takt)
        {
            int k = KiBurgring.Kachel(lx, ly);
            if (k == 0) return;
            int nr = *(short*)(KiBurgring.B + 0x4B6AA50 + (long)k * 2);
            bool mauer = (*(int*)(KiBurgring.B + 0x48F71B0 + (long)k * 4) & 0x100) != 0;
            var da = KiTrupps.Von(p, "jagdturm");
            if (nr <= 0 && !mauer) { foreach (var a in da) KiTrupps.Entlassen(a); return; }
            KiTrupps.Abteilung t;
            if (da.Count > 0) t = da[0];
            else
            {
                var l = Truppen(p, 20).FindAll(i => !KiBurgring.Fern(*(short*)(KiBurgring.Einheit(i) + 0x6E6)));
                l.Sort((a, b) => Abstand(a, lx, ly).CompareTo(Abstand(b, lx, ly)));
                if (l.Count < 4 || (t = KiTrupps.Abzweigen(p, l.GetRange(0, Math.Min(12, l.Count)), "jagdturm", 0)) == null) return;
            }
            if (t.A == k && takt - (long)t.Befehl < 400) return;
            t.A = k; t.Befehl = takt; Befehle++;
            if (nr > 0) GameTribeManagerAPI.Instance.AttackBuilding(t.Trupp, nr); else GameTribeManagerAPI.Instance.AttackWall(t.Trupp, k);
        }

        private static int Abstand(int i, int x, int y) { byte* e = KiBurgring.Einheit(i); return Math.Max(Math.Abs(*(short*)(e + 0x71C) - x), Math.Abs(*(short*)(e + 0x71E) - y)); }
        private static bool Reicht(int p, int i, int x, int y) { byte* e = KiBurgring.Einheit(i); return KiBurgring.Erreichbar(p, *(short*)(e + 0x71C), *(short*)(e + 0x71E), x, y); }
        private static bool JemandErreicht(int p, int x, int y) => Truppen(p, 20, 19, 18, 13, 16).Exists(i => Reicht(p, i, x, y));

        private static bool AufBergfried(int x, int y)
        {
            int t = KiBurgring.Kachel(x, y);
            int nr = t == 0 ? 0 : *(short*)(KiBurgring.B + 0x4B6AA50 + (long)t * 2);
            if (nr <= 0 || nr >= *(int*)(KiBurgring.B + KiBurgring.GEB + 0x50)) return false;
            int typ = *(short*)(KiBurgring.B + KiBurgring.GEB + (long)nr * 0x32C + 0x12E);
            return (typ >= 40 && typ <= 44) || (typ >= 71 && typ <= 73);
        }
    }
}
