// KI-Katapulte und -Tribocke suchen selbst Ziele (ai_catapult_targets).
//
// Arbeitsteilung:
//  - Hier (C#, Simulationstakt): je KI-Gerät das beste Ziel in Wurfweite suchen und in eine Tabelle schreiben.
//  - Hook an 0x18FE13 (hooks.json): steht für die Einheit ein gültiger Eintrag in der Tabelle, werden Ziel und
//    Blickrichtung gesetzt und direkt in Vanillas Schuss-Pfad (0x18FFB7) gesprungen; sonst läuft Vanillas Suche.
//
// Tabelle: ein Eintrag je Einheitennummer, 32 Byte:
//   +0  int  UID der Einheit (0 = leer)
//   +4  int  Zielkachel (0 = kein Ziel)
//   +8  int  Ziel-X
//   +12 int  Ziel-Y
//   +16 int  Blickrichtung 0..7 (0 = Norden, im Uhrzeigersinn)
//   +20 int  Standort bei der Suche (X im unteren, Y im oberen Halbwort)
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Katapulte
    {
        internal static int Suchen;    // durchgeführte Zielsuchen
        internal static int Treffer;   // davon mit Ziel
        internal static int Tabelle;   // KI-Geräte im letzten Durchlauf
        internal static int Angehalten; // unterwegs angehalten, weil ein Ziel in Wurfweite lag

        // Laufziel setzen 0x196280 (Einheitenverwaltung, Einheit, x, y, 0); Ziel +0x744/+0x746, Standort +0x71C/+0x71E
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ZielFn(IntPtr einheiten, int einheit, int x, int y, int null5);
        private static ZielFn _ziel;
        private static ConfigEntry<bool> _unterwegs;
        // Anhalten wie das Spiel einen Fahrzustand verlässt (daten±208_RE_Belagerung.md, Punkt 5): Stopp-Routine 0x196FD0,
        // dann Befehl +0x918 = 0, +0x916 = 0, +0x908 = 0, Wartezeit +0xA14 = 0, +0x74E = 0, Wegfelder 0, Laufziel = Standort.
        // Nur mit Besatzung (+0xA0C == 2) und Munition (+0x9BA > 0) – sonst bliebe das Gerät nutzlos stehen.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StoppFn(IntPtr einheiten, int einheit);
        private static StoppFn _stopp;
        private static bool Anhalten(byte* einheiten, int nr, byte* e)
        {
            if (*(short*)(e + 0xA0C) != 2 || *(short*)(e + 0x9BA) <= 0) return false;
            if (KiBurgring.B_gesetzt && KiBedraengen.Gefuehrt(nr)) return false;   // ai_siege_harass_together führt es gerade zum Warteplatz
            if (_stopp == null) _stopp = (StoppFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_basis + 0x196FD0), typeof(StoppFn));
            _stopp(new IntPtr(einheiten), nr);
            *(short*)(e + 0x752) = 0; *(short*)(e + 0x754) = 0; *(short*)(e + 0x92A) = 0; *(short*)(e + 0x8EC) = 0; *(short*)(e + 0x74E) = 0;
            *(short*)(e + 0x744) = *(short*)(e + 0x71C); *(short*)(e + 0x746) = *(short*)(e + 0x71E);
            *(short*)(e + 0x918) = 0; *(short*)(e + 0x916) = 0; *(int*)(e + 0x908) = 0; *(int*)(e + 0xA14) = 0;
            return true;
        }
        private static bool Laeuft(byte* e) =>
            *(short*)(e + 0x744) != *(short*)(e + 0x71C) || *(short*)(e + 0x746) != *(short*)(e + 0x71E);

        // muss zur Grenze im Hook passen (cmp r15d, 0x4000)
        private const int Plaetze = 0x4000;
        private const int EintragBytes = 32;
        private const int Bewertungsabstand = 80;   // Takte (2 Spielsekunden), je Gerät versetzt
        private const int Weitenabzug = 2;          // wie Vanillas eigene Suche (73/83 bei Weite 75/85)
        private const int LogGrenze = 200;

        private const int EinheitenRva = 0x67E8400, EinheitBytes = 0x490;
        private const int GebaeudeRva = 0x64CCBB0, GebaeudeBytes = 0x32C;
        private const int KarteGueltigRva = 0x3A11EA4, ZeilenStartRva = 0x402FF2C;
        private const int KachelFlagsRva = 0x48F71B0, MauerBesitzerRva = 0x4E79D90, KachelGebaeudeRva = 0x4B6AA50;
        private const int TeamRva = 0x37EDF3C, KiRva = 0x8574C44;
        private const int TypGesundheitRva = 0x2E6710, WurfweiteRva = 0x2DA8F0;

        private const int KartenSeite = 800;
        private const int KachelAnzahl = 0x4E520;
        private const int FlagMauer = 0x100, FlagMauerGesperrt = 0x2, FlagGebaeude = 0x10000400;
        private const int Katapult = 39, Tribock = 40, Lord = 55;

        private struct Ziel
        {
            public int Rang, Weite, Quadrat, Kachel, X, Y, Besitzer, Gebaeudetyp;
        }

        private static byte* _basis;
        private static byte* _tafel;
        private static ConfigEntry<bool> _andereFeinde, _loggen;
        private static readonly bool[] _lordLebt = new bool[9];
        private static int _zeilen;
        private static bool _fehlerGemeldet;

        internal static void Starten(IntPtr basis, long tabZeigerAdr, ConfigFile cfg)
        {
            _andereFeinde = cfg.Bind("Catapults", "OtherEnemies", true,
                "Also fire at enemies other than the besieged player (the besieged player has priority while his lord is alive).");
            _unterwegs = cfg.Bind("Catapults", "ShootOnTheWay", true,
                "Moving, manned AI catapults/trebuchets with ammunition stop as soon as a target is within throwing range, and fire (stopping via 0x196FD0 + state \"ready\").");
            _ziel = (ZielFn)Marshal.GetDelegateForFunctionPointer(new IntPtr((byte*)basis + 0x196280), typeof(ZielFn));
            _loggen = cfg.Bind("Catapults", "TargetLog", false, "Write new targets to the log (max 200 lines).");
            _basis = (byte*)basis;
            _tafel = (byte*)Marshal.AllocHGlobal(Plaetze * EintragBytes);
            for (long i = 0; i < Plaetze * EintragBytes / 8; i++)
                ((long*)_tafel)[i] = 0;
            // ab jetzt liest der Hook die Tabelle; sie ist leer, also bleibt es bis zum ersten Takt bei Vanilla
            *(long*)tabZeigerAdr = (long)_tafel;
            SimTakt.Anmelden("katapulte", Takt, "ai_catapult_targets");
        }

        private static void Takt(int takt)
        {
            try { Durchlauf(takt); }
            catch (Exception e)
            {
                if (!_fehlerGemeldet) { _fehlerGemeldet = true; Plugin.Log.LogError("[ai_catapult_targets] " + e); }
            }
        }

        private static void Durchlauf(int takt)
        {
            byte* einheiten = _basis + EinheitenRva;
            int anzahl = Math.Min(*(int*)einheiten, Plaetze);

            Array.Clear(_lordLebt, 0, _lordLebt.Length);
            for (int i = 1; i < anzahl; i++)
            {
                byte* e = einheiten + (long)i * EinheitBytes;
                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x6E6) != Lord) continue;
                int p = *(short*)(e + 0x6EE);
                if (p >= 1 && p <= 8) _lordLebt[p] = true;
            }

            int geraete = 0;
            for (int i = 1; i < anzahl; i++)
            {
                byte* e = einheiten + (long)i * EinheitBytes;
                int* eintrag = (int*)(_tafel + (long)i * EintragBytes);
                int typ = *(short*)(e + 0x6E6);
                int besitzer = *(short*)(e + 0x6EE);
                if (*(short*)(e + 0x6E4) != 2 || (typ != Katapult && typ != Tribock) || !IstKi(besitzer))
                {
                    eintrag[0] = 0;
                    continue;
                }
                geraete++;
                int uid = *(int*)(e + 0x6F0);
                int standort = *(int*)(e + 0x71C);
                bool neu = eintrag[0] != uid || eintrag[5] != standort;
                bool faellig = (uint)(takt + i) % Bewertungsabstand == 0;
                bool verloren = !neu && eintrag[1] != 0 && !NochGueltig(eintrag[1], besitzer);
                if (neu || faellig || verloren)
                    Bewerten(i, e, typ, besitzer, eintrag);
                // unterwegs: Ziel in Wurfweite → anhalten (Laufziel = eigener Standort), dann schießt die Zielwahl oben
                if (_unterwegs.Value && eintrag[1] != 0 && eintrag[0] == uid && Laeuft(e) && Anhalten(einheiten, i, e))
                {
                    Angehalten++;
                    if (_loggen.Value && _zeilen < LogGrenze) { _zeilen++; Plugin.Log.LogInfo($"[ai_catapult_targets] engine {i} stops on the way at {*(short*)(e + 0x71C)},{*(short*)(e + 0x71E)} for target {eintrag[2]},{eintrag[3]}"); }
                }
            }
            Tabelle = geraete;
        }

        private static void Bewerten(int nummer, byte* e, int typ, int besitzer, int* eintrag)
        {
            Suchen++;
            int ux = *(short*)(e + 0x71C), uy = *(short*)(e + 0x71E);
            int belagert = *(short*)(e + 0xA8A);
            int weite = *(int*)(_basis + WurfweiteRva + (typ == Katapult ? 2 : 3) * 4) - Weitenabzug;

            int uid = *(int*)(e + 0x6F0);
            int alt = eintrag[0] == uid ? eintrag[1] : 0;

            if (!Suche(ux, uy, weite, besitzer, belagert, out Ziel z))
            {
                eintrag[1] = 0;
            }
            else
            {
                Treffer++;
                eintrag[1] = z.Kachel;
                eintrag[2] = z.X;
                eintrag[3] = z.Y;
                eintrag[4] = Richtung(z.X - ux, z.Y - uy);
                if (_loggen.Value && z.Kachel != alt && _zeilen < LogGrenze)
                {
                    _zeilen++;
                    string was = z.Gebaeudetyp == 0 ? "wall" : "building type " + z.Gebaeudetyp;
                    Plugin.Log.LogInfo($"[ai_catapult_targets] engine {nummer} (type {typ}, player {besitzer}, team {Team(besitzer)}) at {ux},{uy} " +
                        $"→ {was} of player {z.Besitzer} (team {Team(z.Besitzer)}) at {z.X},{z.Y}, distance {z.Weite}, besieged {belagert}");
                }
            }
            eintrag[5] = *(int*)(e + 0x71C);
            eintrag[0] = uid;
        }

        private static bool Suche(int ux, int uy, int weite, int selbst, int belagert, out Ziel bestes)
        {
            bestes = new Ziel { Rang = int.MaxValue };
            if (weite <= 0) return false;
            bool nurBelagerter = !_andereFeinde.Value;
            bool vorrangGilt = belagert >= 1 && belagert <= 8 && _lordLebt[belagert];

            int yEnde = Math.Min(KartenSeite - 1, uy + weite);
            int xEnde = Math.Min(KartenSeite - 1, ux + weite);
            for (int y = Math.Max(0, uy - weite); y <= yEnde; y++)
            {
                int zeile = *(int*)(_basis + ZeilenStartRva + y * 12);
                byte* gueltig = _basis + KarteGueltigRva + y * KartenSeite;
                for (int x = Math.Max(0, ux - weite); x <= xEnde; x++)
                {
                    if (gueltig[x] == 0) continue;
                    int kachel = zeile + x;
                    if (!Zielobjekt(kachel, selbst, out int besitzer, out int gebTyp)) continue;
                    if (nurBelagerter && besitzer != belagert) continue;
                    int d = Entfernung(ux, uy, x, y);
                    if (d > weite) continue;

                    bool vorrang = vorrangGilt && besitzer == belagert;
                    int rang = (vorrang ? 0 : 2) + (IstBefestigung(gebTyp) ? 0 : 1);
                    int quadrat = (x - ux) * (x - ux) + (y - uy) * (y - uy);
                    if (rang > bestes.Rang) continue;
                    if (rang == bestes.Rang && (d > bestes.Weite || (d == bestes.Weite && quadrat >= bestes.Quadrat))) continue;
                    bestes = new Ziel { Rang = rang, Weite = d, Quadrat = quadrat, Kachel = kachel, X = x, Y = y, Besitzer = besitzer, Gebaeudetyp = gebTyp };
                }
            }
            return bestes.Rang != int.MaxValue;
        }

        // Liegt auf der Kachel eine feindliche Mauer (gebTyp 0) oder ein feindliches, stehendes, zerstörbares Gebäude?
        private static bool Zielobjekt(int kachel, int selbst, out int besitzer, out int gebTyp)
        {
            besitzer = 0;
            gebTyp = 0;
            if (kachel <= 0 || kachel >= KachelAnzahl) return false;
            int flags = *(int*)(_basis + KachelFlagsRva + (long)kachel * 4);
            if ((flags & (FlagMauer | FlagGebaeude)) == 0) return false;

            if ((flags & FlagMauer) != 0 && (flags & FlagMauerGesperrt) == 0)
            {
                besitzer = (_basis[MauerBesitzerRva + kachel] & 7) + 1;
                if (IstFeind(selbst, besitzer)) return true;
            }
            if ((flags & FlagGebaeude) == 0) return false;

            int nr = *(short*)(_basis + KachelGebaeudeRva + (long)kachel * 2);
            if (nr <= 0 || nr >= *(int*)(_basis + GebaeudeRva + 0x50)) return false;
            byte* g = _basis + GebaeudeRva + (long)nr * GebaeudeBytes;
            if (*(short*)(g + 0x12C) != 2) return false;
            int typ = *(short*)(g + 0x12E);
            if (typ <= 0 || (typ >= 71 && typ <= 73)) return false;           // Bergfried-Türen
            if (*(int*)(_basis + TypGesundheitRva + typ * 4) == 0) return false; // unzerstörbar
            besitzer = *(short*)(g + 0x132);
            gebTyp = typ;
            return IstFeind(selbst, besitzer);
        }

        private static bool NochGueltig(int kachel, int selbst) => Zielobjekt(kachel, selbst, out _, out _);

        private static bool IstBefestigung(int gebTyp) =>
            gebTyp == 0                                 // Mauer
            || (gebTyp >= 45 && gebTyp <= 49)           // Tore, Zugbrücke
            || gebTyp == 60 || gebTyp == 61             // Torhaus, Turm
            || (gebTyp >= 74 && gebTyp <= 78);          // Türme

        private static bool IstKi(int p) => p >= 1 && p <= 8 && *(int*)(_basis + KiRva + p * 4) > 0;

        private static int Team(int p) => *(int*)(_basis + TeamRva + p * 4);

        // dieselbe Regel wie Vanillas Mauersuche: anderer Spieler mit anderem Teamwert
        private static bool IstFeind(int selbst, int anderer) =>
            anderer >= 1 && anderer <= 8 && anderer != selbst && Team(anderer) != Team(selbst);

        // Entfernungsmaß des Spiels (0xE15C0), mit dem Vanilla die Wurfweite prüft
        private static int Entfernung(int x0, int y0, int x1, int y1)
        {
            int dx = Math.Abs(x1 - x0), dy = Math.Abs(y1 - y0);
            int lang = Math.Max(dx, dy), kurz = Math.Min(dx, dy);
            return lang == 0 ? 0 : kurz * 2 / 5 * kurz / lang + lang;
        }

        // 0 = Norden (y kleiner), im Uhrzeigersinn; Grenze zwischen gerade und schräg bei 22,5° (tan ≈ 0,414)
        private static int Richtung(int dx, int dy)
        {
            int ax = Math.Abs(dx), ay = Math.Abs(dy);
            if (ax * 1000 <= ay * 414) return dy <= 0 ? 0 : 4;
            if (ay * 1000 <= ax * 414) return dx >= 0 ? 2 : 6;
            if (dx > 0) return dy < 0 ? 1 : 3;
            return dy < 0 ? 7 : 5;
        }
    }
}
