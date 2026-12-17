// Belagerungstürme – eigener Entwurf für DE. Idee (Türme docken an mehr Mauern, KI-Türme suchen selbst eine Mauer) wie
// UCP3 „Improved Siegeengines“ von Monsterfish_; Code, Regeln und Grenzen hier sind selbst aus dem DE-Spielcode abgeleitet.
//
// o_siege_tower_dock – Türme docken an mehr Mauern (alle Türme, auch die des Spielers):
//   Hook (patches.json) am Anfang von findFreeTileNearby 0x181E30 (rcx = Einheitenverwaltung, edx = Einheit,
//   r8d = Mauerkachel, Rückgabe = Kachel, auf der der Turm zum Andocken steht, 0 = keine). Die Höhle ruft zuerst das
//   Original; liefert es 0, ruft sie über den Zeiger im Datenblock TURMFN die C#-Funktion Andocken.
//   Regel des Spiels (0x181E30, Tabellen 0x336950…0x336A28): Der Turm steht mit der Mitte 2 Kacheln vor der Mauerkachel
//   in einer der 4 Hauptrichtungen, seine 3×3 Kacheln (1–3 vor der Mauer) sind frei (keine Mauer, Maske 0x4A5014B1,
//   kein Gebäude außer Zelt 0x43), die Mauer läuft quer dazu weiter (beide Nachbarn quer sind Mauer), und die Mitte ist
//   vom Turm aus erreichbar (0xE2610).
//   Eigene Erweiterungen:
//     1. Dieselbe Regel um 45° gedreht: Mitte 2 Kacheln diagonal vor der Mauer, Mauer läuft quer dazu diagonal weiter.
//        Unter mehreren Plätzen der, der dem Turm am nächsten liegt.
//     2. Der zusammenhängenden Mauer folgen: Mauerkacheln desselben Besitzers, die über Nachbarkacheln (8 Richtungen) mit
//        der Zielkachel verbunden sind, Schritt für Schritt bis [Belagerungstuerme] MauerSchritte (4) weit; je Kachel
//        erst die Spielregel, dann die gedrehte. Die Reihenfolge hängt nur von der Karte ab, nicht vom Turm – der Turm
//        vergleicht unterwegs die Antwort mit seiner gespeicherten Andockkachel +0xA10.
//
// ai_siege_tower_walls – KI-Türme suchen selbst eine Mauer (C# im Simulationstakt, alle 2 s je Turm):
//   Betroffen: KI-Turm (Typ 58), lebend, Befehl +0x918 = 0 mit 4 Mann Besatzung (+0xA0C, steht bereit), 1 (fährt frei)
//   oder 0x65 (fährt zur Mauer).
//   Nicht während die KI zum Rückzug bläst (Spielerblock 0x379ADD0 + p·0x583C + 0x2BA4 = 8 Rückzug befohlen, 9 Heimweg; Abstimmung mit KiAngriffDE).
//   Ohne Mauerauftrag (+0x9F4 ≠ 0x17) sucht er eine Mauer. Mit Auftrag wird nur geprüft, ob er vorankommt: wird der
//   Abstand zum Andockplatz 30 s lang nicht kleiner, gilt die Mauer als nicht erreichbar (für 2 min gesperrt) und er sucht neu.
//   Findet er keine Mauer, fährt er (MitHeer) zur Mitte der Angriffstruppen seiner KI (Rolle +0xA82 = 10–20), wenn er
//   mehr als 8 Kacheln davon entfernt ist – so ist er zur Stelle, sobald eine Mauer in Reichweite kommt.
//   Suche: alle feindlichen Mauerkacheln im Quadrat ±Suchweite (Standard 80) sammeln, nach Rang (zuerst die Mauer des
//   belagerten Spielers +0xA8A, dann anderer Feinde) und Abstand ordnen und der Reihe nach findFreeTileNearby fragen
//   (höchstens [Belagerungstuerme] Proben = 24). Benachbarte Mauerkacheln (Abstand < 3 zu einer schon gefragten) werden
//   übersprungen – der Hook fragt sie ohnehin mit.
//   Auftrag mit denselben Feldern, die das Spiel selbst bei 0x1602A0…0x160333 setzt (Ziel 0x196280, +0x9F4 = 0x17,
//   +0x918 = 0x65, +0x98E/+0xA00 Mauer, +0xA10 Andockplatz, +0xA40/+0xA42 Mauer x/y).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Belagerungstuerme
    {
        // ---- Zähler (Log/Abnahme)
        internal static int Gedreht, Gefolgt, Keine;                     // Andocken, wenn das Original 0 lieferte
        internal static int Auftraege, OhneMauer, Festgefahren, MitHeer; // KI-Türme

        private const int FreiRva = 0x181E30, NavRva = 0xE2610, PfRva = 0x60AD660, ZielRva = 0x196280;
        private const int EinheitenRva = 0x67E8400, EinheitBytes = 0x490;
        private const int GebaeudeRva = 0x64CCBB0, GebaeudeBytes = 0x32C;
        private const int GueltigRva = 0x3A11EA4, ZeilenRva = 0x402FF2C, KachelYRva = 0x3AAE2A4, FlagsRva = 0x48F71B0;
        private const int MauerBesitzerRva = 0x4E79D90, KachelGebaeudeRva = 0x4B6AA50, GebietRva = 0x50EC690;
        private const int TeamRva = 0x37EDF3C, KiRva = 0x8574C44;
        private const int SpielerblockRva = 0x379ADD0, SpielerBytes = 0x583C, AngriffZustand = 0x2BA4;
        private const int Seite = 800, KachelAnzahl = 0x4E520;
        private const int FlagMauer = 0x100, FlagGesperrt = 0x2, FlagBlockiert = 0x4A5014B1;
        private const int Zelt = 0x43, Turm = 58;

        // Einheit (relativ zur Einheitenverwaltung + n·0x490)
        private const int EZustand = 0x6E4, ETyp = 0x6E6, EBesitzer = 0x6EE, EUid = 0x6F0, EX = 0x71C, EY = 0x71E, EKachel = 0x72C;
        private const int EStirbt = 0x8F8, EBefehl = 0x918, EZiel = 0x98E, EZielart = 0x9F4, EMauer = 0xA00, EAndock = 0xA10;
        private const int EMauerX = 0xA40, EMauerY = 0xA42, EBelagert = 0xA8A, EBesatzung = 0xA0C;
        private const short ZielartMauer = 0x17, BefehlZurMauer = 0x65, BefehlFrei = 1;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FreiFn(IntPtr einheiten, int einheit, int mauer);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NavFn(IntPtr pf, int besitzer, int von, int nach, int null5);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ZielFn(IntPtr einheiten, int einheit, int x, int y, int null5);

        private static byte* _b;
        private static FreiFn _andockenRueckruf;   // hält den Delegaten am Leben (Zeiger steht im Datenblock)
        private static FreiFn _original;           // Trampolin der Höhle: Originalbefehle + Sprung nach 0x181E3E
        private static FreiFn _frei;               // 0x181E30 samt Hook (für die Mauersuche)
        private static NavFn _nav;
        private static ZielFn _ziel;
        private static ConfigEntry<bool> _loggen;
        private static ConfigEntry<int> _suchweite, _proben, _mauerSchritte;
        private static ConfigEntry<bool> _mitHeer;
        private static bool _fehlerAndocken, _fehlerTakt;
        private static int _zeilen;

        private static void Grundlagen(IntPtr basis, ConfigFile cfg)
        {
            if (_b != null) return;
            _b = (byte*)basis;
            _nav = (NavFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + NavRva), typeof(NavFn));
            _ziel = (ZielFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + ZielRva), typeof(ZielFn));
            _frei = (FreiFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + FreiRva), typeof(FreiFn));
            _loggen = cfg.Bind("SiegeTowers", "Log", false, "Write docking spots and tower orders to the log (max 300 lines).");
            _suchweite = cfg.Bind("SiegeTowers", "SearchRange", 80, "An AI tower looks for a wall this many tiles far (per axis).");
            _proben = cfg.Bind("SiegeTowers", "Probes", 24, "An AI tower asks at most this many wall spots for a docking spot per search.");
            _mitHeer = cfg.Bind("SiegeTowers", "FollowArmy", true, "When an AI tower finds no wall, it drives to the center of the attack troops of its AI (role 10-20).");
            _mauerSchritte = cfg.Bind("SiegeTowers", "WallSteps", 4, "Docking follows the wall this many tiles when the target tile has no room.");
        }

        // ================================================================ o_siege_tower_dock
        internal static void AndockenStarten(IntPtr basis, long fnZelle, long bitZelle, ConfigFile cfg)
        {
            Grundlagen(basis, cfg);
            byte* stelle = _b + FreiRva;
            if (stelle[0] != 0xE9) { Plugin.Log.LogError("[o_siege_tower_dock] Hook at 0x181E30 missing - docking stays vanilla."); return; }
            byte* hoehle = stelle + 5 + *(int*)(stelle + 1);
            if (hoehle[0] != 0x53 || hoehle[1] != 0x56 || hoehle[2] != 0x57 || hoehle[54] != 0x48)
            { Plugin.Log.LogError("[o_siege_tower_dock] Code cave unexpected - docking stays vanilla."); return; }
            _original = (FreiFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(hoehle + 54), typeof(FreiFn));
            _andockenRueckruf = Andocken;
            _uebergang = Uebergang;
            *(long*)bitZelle = Marshal.GetFunctionPointerForDelegate(_uebergang).ToInt64();
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_andockenRueckruf).ToInt64();
            Plugin.Log.LogInfo("[o_siege_tower_dock] Docking at diagonal walls and along the wall active.");
        }

        // Übergang Turm ↔ Mauer. 0xE0770 gibt für ein Belagerungsturm-Gebäude (Typ 69, 3×3) nur die vier geraden Übergänge frei: je Kachel ein
        // Byte Richtungsbits in 0x51890D0 (N 1, NO 2, O 4, SO 8, S 0x10, SW 0x20, W 0x40, NW 0x80), jeweils an der Kantenmitte. Dockt der Turm
        // über Eck (Gedreht45), berührt nur seine Ecke die Mauer – ohne diese Bits kommt niemand hinüber. Läuft in jedem Aufruf von 0xE0770
        // (Bau und jede Neuberechnung 0xC5040), hängt nur von der Karte ab.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void UebergangFn(int gebaeude);
        private static UebergangFn _uebergang;
        internal static int Eckuebergaenge;
        private static void Uebergang(int gebaeude)
        {
            try
            {
                if (gebaeude <= 0 || gebaeude >= 20000) return;
                byte* g = _b + GebaeudeRva + (long)gebaeude * GebaeudeBytes;
                int mx = *(short*)(g + 0x14A) + 1, my = *(short*)(g + 0x14C) + 1;
                for (int a = -1; a <= 1; a += 2)
                    for (int b = -1; b <= 1; b += 2)
                    {
                        int ecke = KachelAn(mx + a, my + b), mauer = MauerAn(mx + 2 * a, my + 2 * b);
                        if (ecke < 0 || mauer < 0) continue;
                        int hin = a > 0 ? (b > 0 ? 8 : 2) : (b > 0 ? 0x20 : 0x80);
                        int her = a > 0 ? (b > 0 ? 0x80 : 0x20) : (b > 0 ? 2 : 8);
                        _b[0x51890D0 + ecke] |= (byte)hin;
                        _b[0x51890D0 + mauer] |= (byte)her;
                        Eckuebergaenge++;
                    }
            }
            catch (Exception e) { if (!_fehlerAndocken) { _fehlerAndocken = true; Plugin.Log.LogError("[o_siege_tower_dock] " + e); } }
        }

        // Wird nur gerufen, wenn das Original 0 liefert.
        private static int Andocken(IntPtr einheiten, int einheit, int mauer)
        {
            try
            {
                if (einheit <= 0 || !XY(mauer, out int x0, out int y0) || MauerAn(x0, y0) < 0) { Keine++; return 0; }
                int r = Gedreht45(einheit, mauer);
                if (r != 0) { Gedreht++; Melden("diagonal", einheit, mauer, mauer, r); return r; }

                // der zusammenhängenden Mauer folgen (Breitensuche, feste Nachbarreihenfolge)
                int besitzer = _b[MauerBesitzerRva + mauer] & 7;
                int schritte = Math.Max(0, Math.Min(10, _mauerSchritte.Value));
                var gesehen = new HashSet<int> { mauer };
                var front = new List<int> { mauer };
                for (int s = 1; s <= schritte && front.Count > 0; s++)
                {
                    var naechste = new List<int>();
                    foreach (int k in front)
                    {
                        XY(k, out int kx, out int ky);
                        for (int n = 0; n < 8; n++)
                        {
                            int t = MauerAn(kx + Nachbar[n, 0], ky + Nachbar[n, 1]);
                            if (t < 0 || !gesehen.Add(t) || (_b[MauerBesitzerRva + t] & 7) != besitzer) continue;
                            naechste.Add(t);
                            r = _original(einheiten, einheit, t);
                            if (r == 0) r = Gedreht45(einheit, t);
                            if (r != 0) { Gefolgt++; Melden("along", einheit, mauer, t, r); return r; }
                        }
                    }
                    front = naechste;
                }
                Keine++;
                return 0;
            }
            catch (Exception e)
            {
                if (!_fehlerAndocken) { _fehlerAndocken = true; Plugin.Log.LogError("[o_siege_tower_dock] " + e); }
                return 0;
            }
        }

        // erst gerade, dann schräg; im Uhrzeigersinn ab Norden
        private static readonly int[,] Nachbar = { { 0, -1 }, { 1, 0 }, { 0, 1 }, { -1, 0 }, { 1, -1 }, { 1, 1 }, { -1, 1 }, { -1, -1 } };

        // Spielregel um 45° gedreht: Blick (a, b) diagonal, Mauer läuft quer dazu (Nachbarn (x+b, y−a)… ergibt hier
        // (x+a, y−b) und (x−a, y+b)), Mitte (x+2a, y+2b), 3×3 frei, erreichbar.
        private static int Gedreht45(int einheit, int mauer)
        {
            if (!XY(mauer, out int x, out int y)) return 0;
            byte* e = Einheit(einheit);
            int besitzer = *(short*)(e + EBesitzer);
            int ux = *(short*)(e + EX), uy = *(short*)(e + EY);
            int eigene = *(int*)(e + EKachel);
            if (eigene <= 0 || eigene >= KachelAnzahl) return 0;
            int vonGebiet = *(short*)(_b + GebietRva + (long)eigene * 2);
            int beste = 0, besterAbstand = int.MaxValue;
            for (int a = -1; a <= 1; a += 2)
                for (int b = -1; b <= 1; b += 2)
                {
                    if (MauerAn(x + a, y - b) < 0 || MauerAn(x - a, y + b) < 0) continue;
                    int cx = x + 2 * a, cy = y + 2 * b;
                    if (!Frei3x3(cx, cy)) continue;
                    int mitte = KachelAn(cx, cy);
                    if (mitte < 0) continue;
                    int nachGebiet = *(short*)(_b + GebietRva + (long)mitte * 2);
                    if (_nav(new IntPtr(_b + PfRva), besitzer, vonGebiet, nachGebiet, 0) == 0) continue;
                    int abstand = (cx - ux) * (cx - ux) + (cy - uy) * (cy - uy);
                    if (abstand < besterAbstand) { besterAbstand = abstand; beste = mitte; }
                }
            return beste;
        }

        private static bool Frei3x3(int cx, int cy)
        {
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                    if (!Frei(cx + ox, cy + oy)) return false;
            return true;
        }

        private static void Melden(string art, int einheit, int mauer, int genutzt, int platz)
        {
            if (!_loggen.Value || _zeilen >= 300) return;
            _zeilen++;
            XY(mauer, out int mx, out int my); XY(genutzt, out int gx, out int gy); XY(platz, out int px, out int py);
            Plugin.Log.LogInfo($"[o_siege_tower_dock] Tower {einheit}: wall {mx},{my} -> {art} at {gx},{gy}, stands at {px},{py}");
        }

        // ================================================================ ai_siege_tower_walls
        private const int Pruefabstand = 80;        // Takte je Turm (2 s bei 40 Takten/s), versetzt
        private const int KeinFortschritt = 15;     // Prüfungen ohne Annäherung (30 s) → Mauer sperren
        private const int SperrTakte = 4800;        // 2 min
        private const int Plaetze = 0x4000;
        private sealed class Turmdaten
        {
            public int Uid, Bester = int.MaxValue, OhneFortschritt, Modus;
            public readonly Dictionary<int, int> Gesperrt = new Dictionary<int, int>();   // Mauerkachel → gesperrt bis Takt
        }
        private static readonly Turmdaten[] _tuerme = new Turmdaten[Plaetze];

        internal static void BefehleStarten(IntPtr basis, ConfigFile cfg)
        {
            Grundlagen(basis, cfg);
            SimTakt.Anmelden("belagerungstuerme", Takt, "ai_siege_tower_walls");
        }

        private static void Takt(int takt)
        {
            try { Durchlauf(takt); }
            catch (Exception e)
            {
                if (!_fehlerTakt) { _fehlerTakt = true; Plugin.Log.LogError("[ai_siege_tower_walls] " + e); }
            }
        }

        private static void Durchlauf(int takt)
        {
            byte* einheiten = _b + EinheitenRva;
            int anzahl = Math.Min(*(int*)einheiten, Plaetze);
            for (int i = 1; i < anzahl; i++)
            {
                if ((uint)(takt + i * 7) % Pruefabstand != 0) continue;
                byte* e = einheiten + (long)i * EinheitBytes;
                if (*(short*)(e + ETyp) != Turm || *(short*)(e + EZustand) != 2 || *(short*)(e + EStirbt) != 0) continue;
                int besitzer = *(short*)(e + EBesitzer);
                if (!IstKi(besitzer)) continue;
                // KI bläst zum Rückzug oder ist auf dem Heimweg (Angriffszustand Spielerblock +0x2BA4 = 8 bzw. 9): keine Aufträge
                int angriff = *(int*)(_b + SpielerblockRva + (long)besitzer * SpielerBytes + AngriffZustand);
                if (angriff == 8 || angriff == 9) continue;
                int uid = *(int*)(e + EUid);
                var d = _tuerme[i];
                if (d == null || d.Uid != uid) _tuerme[i] = d = new Turmdaten { Uid = uid };

                short befehl = *(short*)(e + EBefehl);
                // 0 mit voller Besatzung (+0xA0C = 4) = steht bereit (0x15EDA1); 1 = fährt frei; 0x65 = fährt zur Mauer.
                // Alles andere (6 wartet auf Besatzung, 8 dockt, angedockt …) bleibt dem Spiel.
                bool bereit = befehl == 0 && *(short*)(e + EBesatzung) == 4;
                if (!bereit && befehl != BefehlFrei && befehl != BefehlZurMauer) continue;
                int x = *(short*)(e + EX), y = *(short*)(e + EY);

                if (*(short*)(e + EZielart) == ZielartMauer && befehl == BefehlZurMauer)
                {
                    XY(*(int*)(e + EAndock), out int ax, out int ay);
                    int abstand = Math.Max(Math.Abs(ax - x), Math.Abs(ay - y));
                    if (abstand < d.Bester) { d.Bester = abstand; d.OhneFortschritt = 0; continue; }
                    if (++d.OhneFortschritt < KeinFortschritt) continue;
                    Festgefahren++;
                    d.Gesperrt[*(int*)(e + EMauer)] = takt + SperrTakte;
                    Log($"Tower {i} (player {besitzer}) at {x},{y} gets no closer to wall {ax},{ay} - wall blocked for 2 min");
                }
                d.Bester = int.MaxValue;
                d.OhneFortschritt = 0;

                int belagert = *(short*)(e + EBelagert);
                if (!IstFeind(besitzer, belagert)) belagert = 0;
                int mauer = MauerSuchen(i, x, y, besitzer, belagert, d, takt, out int platz);
                if (mauer == 0)
                {
                    if (d.Modus != 2 && d.Modus != 3) { OhneMauer++; Log($"Tower {i} (player {besitzer}) at {x},{y}: no wall to dock at"); }
                    if (_mitHeer.Value && HeerMitte(besitzer, takt, out int hx, out int hy) && Math.Max(Math.Abs(hx - x), Math.Abs(hy - y)) > HeerAbstand)
                    {
                        if (_ziel(new IntPtr(_b + EinheitenRva), i, hx, hy, 0) != 0)
                        {
                            *(short*)(e + EBefehl) = BefehlFrei;
                            MitHeer++;
                            if (d.Modus != 3) Log($"Tower {i} (player {besitzer}) at {x},{y} drives with the army to {hx},{hy}");
                            d.Modus = 3;
                            continue;
                        }
                    }
                    if (d.Modus != 3) d.Modus = 2;
                    continue;
                }
                ZurMauer(i, e, mauer, platz);
                Auftraege++;
                d.Modus = 1;
                XY(mauer, out int mx, out int my); XY(platz, out int px, out int py);
                Log($"Tower {i} (player {besitzer}) at {x},{y} -> wall of player {(_b[MauerBesitzerRva + mauer] & 7) + 1} at {mx},{my}, docking spot {px},{py}");
            }
        }


        // Mitte der Angriffstruppen (Einheit +0xA82 Rolle 10–20, lebend, kein Belagerungsgerät) je Spieler, einmal je Takt berechnet
        private const int ERolle = 0xA82, HeerAbstand = 8;
        private static int _heerTakt = -1;
        private static readonly long[] _heerX = new long[9], _heerY = new long[9], _heerN = new long[9];
        private static bool HeerMitte(int p, int takt, out int x, out int y)
        {
            x = y = 0;
            if (_heerTakt != takt)
            {
                _heerTakt = takt;
                Array.Clear(_heerX, 0, 9); Array.Clear(_heerY, 0, 9); Array.Clear(_heerN, 0, 9);
                byte* einheiten = _b + EinheitenRva;
                int anzahl = Math.Min(*(int*)einheiten, Plaetze);
                for (int i = 1; i < anzahl; i++)
                {
                    byte* e = einheiten + (long)i * EinheitBytes;
                    if (*(short*)(e + EZustand) != 2 || *(short*)(e + EStirbt) != 0) continue;
                    int rolle = *(short*)(e + ERolle), typ = *(short*)(e + ETyp), q = *(short*)(e + EBesitzer);
                    if (rolle < 10 || rolle > 20 || q < 1 || q > 8 || typ == Turm || (typ >= 39 && typ <= 41) || typ == 60 || typ == 77) continue;
                    _heerX[q] += *(short*)(e + EX); _heerY[q] += *(short*)(e + EY); _heerN[q]++;
                }
            }
            if (p < 1 || p > 8 || _heerN[p] == 0) return false;
            x = (int)(_heerX[p] / _heerN[p]); y = (int)(_heerY[p] / _heerN[p]);
            return true;
        }

        private static int MauerSuchen(int einheit, int ux, int uy, int besitzer, int belagert, Turmdaten d, int takt, out int platz)
        {
            platz = 0;
            int w = Math.Max(5, Math.Min(300, _suchweite.Value));
            var kandidaten = new List<long>();   // Rang·2^40 + Abstand²·2^20… als Sortierschlüssel, Kachel getrennt
            var kacheln = new List<int>();
            for (int y = Math.Max(0, uy - w); y <= Math.Min(Seite - 1, uy + w); y++)
                for (int x = Math.Max(0, ux - w); x <= Math.Min(Seite - 1, ux + w); x++)
                {
                    int t = MauerAn(x, y);
                    if (t < 0) continue;
                    int eigner = (_b[MauerBesitzerRva + t] & 7) + 1;
                    if (!IstFeind(besitzer, eigner)) continue;
                    if (d.Gesperrt.TryGetValue(t, out int bis) && bis > takt) continue;
                    long rang = belagert != 0 && eigner != belagert ? 1 : 0;
                    long q = (long)(x - ux) * (x - ux) + (long)(y - uy) * (y - uy);
                    kandidaten.Add((rang << 40) | (q << 20) | (uint)kacheln.Count);
                    kacheln.Add(t);
                }
            kandidaten.Sort();
            var gefragt = new List<(int X, int Y)>();
            int proben = 0, grenze = Math.Max(1, Math.Min(200, _proben.Value));
            IntPtr einheitenZeiger = new IntPtr(_b + EinheitenRva);
            foreach (long k in kandidaten)
            {
                int t = kacheln[(int)(k & 0xFFFFF)];
                XY(t, out int tx, out int ty);
                bool nah = false;
                foreach (var g in gefragt) if (Math.Max(Math.Abs(g.X - tx), Math.Abs(g.Y - ty)) < 3) { nah = true; break; }
                if (nah) continue;
                gefragt.Add((tx, ty));
                int p = _frei(einheitenZeiger, einheit, t);
                if (p != 0) { platz = p; return t; }
                if (++proben >= grenze) break;
            }
            return 0;
        }

        // wie das Spiel bei 0x1602A0…0x160333
        private static void ZurMauer(int einheit, byte* e, int mauer, int platz)
        {
            XY(platz, out int px, out int py);
            XY(mauer, out int mx, out int my);
            _ziel(new IntPtr(_b + EinheitenRva), einheit, px, py, 0);
            *(short*)(e + EZielart) = ZielartMauer;
            *(short*)(e + EBefehl) = BefehlZurMauer;
            *(short*)(e + EZiel) = (short)mauer;
            *(int*)(e + EMauer) = mauer;
            *(int*)(e + EAndock) = platz;
            *(short*)(e + EMauerX) = (short)mx;
            *(short*)(e + EMauerY) = (short)my;
        }

        private static void Log(string text)
        {
            if (!_loggen.Value || _zeilen >= 300) return;
            _zeilen++;
            Plugin.Log.LogInfo("[ai_siege_tower_walls] " + text);
        }

        // ================================================================ Karte
        private static byte* Einheit(int n) => _b + EinheitenRva + (long)n * EinheitBytes;

        private static bool XY(int kachel, out int x, out int y)
        {
            x = y = -1;
            if (kachel <= 0 || kachel >= KachelAnzahl) return false;
            y = *(short*)(_b + KachelYRva + (long)kachel * 2);
            if (y < 0 || y >= Seite) return false;
            x = kachel - *(int*)(_b + ZeilenRva + y * 12);
            return x >= 0 && x < Seite;
        }

        private static int KachelAn(int x, int y)
        {
            if ((uint)x >= Seite || (uint)y >= Seite) return -1;
            if (_b[GueltigRva + y * Seite + x] == 0) return -1;
            return *(int*)(_b + ZeilenRva + y * 12) + x;
        }

        // Mauerkachel (Flag 0x100) ohne Sperrflag 0x2 – wie die Mauersuche der Katapulte
        private static int MauerAn(int x, int y)
        {
            int t = KachelAn(x, y);
            if (t < 0) return -1;
            int f = *(int*)(_b + FlagsRva + (long)t * 4);
            return (f & FlagMauer) != 0 && (f & FlagGesperrt) == 0 ? t : -1;
        }

        // wie die Freiprüfung in 0x181E30: keine Mauer, nichts aus Maske 0x4A5014B1, kein Gebäude außer Zelt 0x43
        private static bool Frei(int x, int y)
        {
            int t = KachelAn(x, y);
            if (t < 0) return false;
            int f = *(int*)(_b + FlagsRva + (long)t * 4);
            if ((f & FlagMauer) != 0 || (f & FlagBlockiert) != 0) return false;
            int g = *(short*)(_b + KachelGebaeudeRva + (long)t * 2);
            return g == 0 || *(short*)(_b + GebaeudeRva + (long)g * GebaeudeBytes + 0x12E) == Zelt;
        }

        private static bool IstKi(int p) => p >= 1 && p <= 8 && *(int*)(_b + KiRva + p * 4) > 0;
        private static int Team(int p) => *(int*)(_b + TeamRva + p * 4);
        private static bool IstFeind(int selbst, int anderer) =>
            anderer >= 1 && anderer <= 8 && anderer != selbst && Team(anderer) != Team(selbst);
    }
}
