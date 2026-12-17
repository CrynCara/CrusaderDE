// KI repariert ihre Gebäude (ai_repair). Läuft vollständig im Simulationstakt und benutzt die Spielfunktionen
// für Reparieren (0xD5030), Abbuchen (0xB7D80) und den KI-Einkauf (0x29650).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class KiReparatur
    {
        internal static int Repariert;   // ausgeführte Reparaturen
        internal static int Geprueft;    // Prüfdurchläufe (je KI und Fälligkeit einer)
        internal static int Gekauft;     // am Markt gekaufte Einheiten Holz/Stein

        private const int TakteJeSekunde = 40;
        private const int WartenOhneArbeit = 2 * TakteJeSekunde;
        private const int LogGrenze = 300;

        private const int EinheitenRva = 0x67E8400, EinheitBytes = 0x490;
        private const int GebaeudeRva = 0x64CCBB0, GebaeudeBytes = 0x32C;
        private const int ZeilenStartRva = 0x402FF2C, KarteGueltigRva = 0x3A11EA4, KachelGebaeudeRva = 0x4B6AA50;
        private const int TeamRva = 0x37EDF3C, KiRva = 0x8574C44;
        private const int BestandRva = 0x379B2A0, SpielerBytes = 0x583C;
        private const int BaukostenRva = 0x67E5B8C;
        private const int HandelRva = 0x366C210, PreisVersatz = 0x1817B8;

        private const int Holz = 2, Stein = 4, Gold = 15;
        private const int Marktplatz = 26;
        private const int KartenSeite = 800;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ReparierenFn(int spieler, int gebaeude, int holz, int stein, int uid);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void AbbuchenFn(IntPtr gebaeudeBasis, int spieler, int ware, int menge, int null0);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int KaufenFn(IntPtr spielerBasis, int spieler, int ware, int menge);

        private struct Auftrag
        {
            public int Nummer, Uid, Typ, Hp, Max, Holz, Stein, Gold;
        }

        private static byte* _basis;
        private static ReparierenFn _reparieren;
        private static AbbuchenFn _abbuchen;
        private static KaufenFn _kaufen;
        private static ConfigEntry<int> _intervall, _schaden, _mindestGold, _abstand;
        private static ConfigEntry<bool> _kostetGold, _nachkaufen, _loggen;
        private static readonly int[] _faellig = new int[9];
        private static int _letzterTakt, _zeilen;
        private static bool _fehlerGemeldet;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            const string a = "AiRepair";
            _intervall = cfg.Bind(a, "IntervalSeconds", 60, "Max one repair per AI in this time (game seconds).");
            _schaden = cfg.Bind(a, "DamagePercent", 20, "A building is repaired from this much damage on.");
            _mindestGold = cfg.Bind(a, "MinGold", 2000, "Only repair when the AI has more gold than this.");
            _abstand = cfg.Bind(a, "EnemyDistance", 15, "No repair when an enemy unit is closer than this (tiles).");
            _kostetGold = cfg.Bind(a, "CostsGold", true, "Also pay the gold part of the build cost, besides wood and stone.");
            _nachkaufen = cfg.Bind(a, "BuyMissing", true, "Buy missing wood/stone at the market.");
            _loggen = cfg.Bind(a, "Log", true, "Write repairs to the log (max 300 lines).");

            _basis = (byte*)basis;
            // Stellen im Inneren der Funktionen prüfen (der Anfang kann von anderen Mods umgeleitet sein)
            if (!Passt(0xD5068, 0x42, 0x39, 0x84, 0x36, 0x34, 0x01) || !Passt(0xD50E8, 0x66, 0x42, 0x89, 0x84, 0x36, 0x68)
                || !Passt(0x29684, 0xE8, 0x87, 0x54, 0x0A, 0x00) || !Passt(0xB7DA5, 0x83, 0x3D, 0x7C, 0xE1, 0x5A, 0x03))
            {
                Plugin.Log.LogWarning("[ai_repair] Game functions do not match this build - function stays off.");
                return;
            }
            _reparieren = Funktion<ReparierenFn>(0xD5030);
            _abbuchen = Funktion<AbbuchenFn>(0xB7D80);
            _kaufen = Funktion<KaufenFn>(0x29650);
            SimTakt.Anmelden("kireparatur", Takt, "ai_repair");
        }

        private static T Funktion<T>(int rva) where T : class =>
            Marshal.GetDelegateForFunctionPointer(new IntPtr(_basis + rva), typeof(T)) as T;

        private static bool Passt(int rva, params byte[] soll)
        {
            for (int i = 0; i < soll.Length; i++)
                if (_basis[rva + i] != soll[i]) return false;
            return true;
        }

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt)   // andere Mission oder älterer Spielstand
                    Array.Clear(_faellig, 0, _faellig.Length);
                _letzterTakt = takt;

                for (int p = 1; p <= 8; p++)
                {
                    if (*(int*)(_basis + KiRva + p * 4) <= 0) { _faellig[p] = 0; continue; }
                    if (takt < _faellig[p]) continue;
                    bool getan = Pruefen(p);
                    int pause = getan ? Math.Max(1, _intervall.Value) * TakteJeSekunde : WartenOhneArbeit;
                    _faellig[p] = takt + pause;
                }
            }
            catch (Exception e)
            {
                if (!_fehlerGemeldet) { _fehlerGemeldet = true; Plugin.Log.LogError("[ai_repair] " + e); }
            }
        }

        private static int* Bestand(int spieler, int ware) => (int*)(_basis + BestandRva + (long)spieler * SpielerBytes + ware * 4);

        private static bool Pruefen(int spieler)
        {
            Geprueft++;
            if (*Bestand(spieler, Gold) <= _mindestGold.Value) return false;

            byte* gebaeude = _basis + GebaeudeRva;
            int anzahl = *(int*)(gebaeude + 0x50);
            bool hatMarkt = false;
            var offen = new List<Auftrag>();
            for (int i = 1; i < anzahl; i++)
            {
                byte* g = gebaeude + (long)i * GebaeudeBytes;
                if (*(short*)(g + 0x12C) != 2 || *(short*)(g + 0x132) != spieler) continue;
                int typ = *(short*)(g + 0x12E);
                if (typ == Marktplatz) hatMarkt = true;
                int hp = *(short*)(g + 0x168), max = *(short*)(g + 0x16A);
                if (max <= 0 || hp >= max || (max - hp) * 100 < _schaden.Value * max) continue;
                if (*(short*)(g + 0x31A) != 0) continue;   // brennt
                offen.Add(new Auftrag { Nummer = i, Uid = *(int*)(g + 0x134), Typ = typ, Hp = hp, Max = max });
            }
            // größter Schadensanteil zuerst, bei Gleichstand die kleinere Nummer
            offen.Sort((x, y) =>
            {
                int c = ((long)(y.Max - y.Hp) * x.Max).CompareTo((long)(x.Max - x.Hp) * y.Max);
                return c != 0 ? c : x.Nummer.CompareTo(y.Nummer);
            });

            // ist das schlimmste Gebäude gesperrt (Feind) oder nicht bezahlbar, kommt das nächste dran
            foreach (var auftrag in offen)
            {
                if (FeindNahe(spieler, auftrag.Nummer)) continue;
                var a = auftrag;
                Kosten(ref a);
                if (Ausfuehren(spieler, a, hatMarkt)) return true;
            }
            return false;
        }

        // wie die Reparatur durch den Spieler (0xB6F70): Schadensanteil der Baukosten, mindestens 1
        private static void Kosten(ref Auftrag a)
        {
            int* preis = (int*)(_basis + BaukostenRva + a.Typ * 20);
            a.Holz = Anteil(preis[0], a.Max - a.Hp, a.Max);
            a.Stein = Anteil(preis[1], a.Max - a.Hp, a.Max);
            a.Gold = _kostetGold.Value ? Anteil(preis[4], a.Max - a.Hp, a.Max) : 0;
        }

        private static int Anteil(int baukosten, int schaden, int max) =>
            baukosten <= 0 ? 0 : Math.Max(1, schaden * baukosten / max);

        // Preis wie im Spiel (0xCEB10): (Preis für 5 Stück / 5) je Stück
        private static int Kaufpreis(int ware, int menge) => *(int*)(_basis + HandelRva + ware * 8 + PreisVersatz) / 5 * menge;

        private static bool Ausfuehren(int spieler, Auftrag a, bool hatMarkt)
        {
            int gold = *Bestand(spieler, Gold);
            int holzFehlt = Math.Max(0, a.Holz - *Bestand(spieler, Holz));
            int steinFehlt = Math.Max(0, a.Stein - *Bestand(spieler, Stein));
            int einkauf = 0;
            if (holzFehlt > 0 || steinFehlt > 0)
            {
                if (!_nachkaufen.Value || !hatMarkt) return false;
                einkauf = Kaufpreis(Holz, holzFehlt) + Kaufpreis(Stein, steinFehlt);
                if (gold - einkauf - a.Gold < _mindestGold.Value) return false;
            }
            if (a.Gold > gold) return false;

            var spielerBasis = new IntPtr(_basis + HandelRva);
            if (!Nachkaufen(spielerBasis, spieler, Holz, holzFehlt) || !Nachkaufen(spielerBasis, spieler, Stein, steinFehlt))
                return false;

            _reparieren(spieler, a.Nummer, a.Holz, a.Stein, a.Uid);
            byte* g = _basis + GebaeudeRva + (long)a.Nummer * GebaeudeBytes;
            if (*(short*)(g + 0x168) != *(short*)(g + 0x16A)) return false;   // vom Spiel abgelehnt

            if (a.Gold > 0)
                _abbuchen(new IntPtr(_basis + GebaeudeRva), spieler, Gold, a.Gold, 0);
            Repariert++;
            if (_loggen.Value && _zeilen < LogGrenze)
            {
                _zeilen++;
                Plugin.Log.LogInfo($"[ai_repair] Player {spieler}: building {a.Nummer} (type {a.Typ}) {a.Hp}/{a.Max} repaired - " +
                    $"wood {a.Holz}, stone {a.Stein}, gold {a.Gold}; bought wood {holzFehlt}, stone {steinFehlt} for {einkauf}; gold {gold} -> {*Bestand(spieler, Gold)}");
            }
            return true;
        }

        private static bool Nachkaufen(IntPtr spielerBasis, int spieler, int ware, int menge)
        {
            if (menge <= 0) return true;
            if (_kaufen(spielerBasis, spieler, ware, menge) == 0) return false;   // z. B. Lager voll
            Gekauft += menge;
            return true;
        }

        // Steht eine lebende feindliche Einheit näher als FeindAbstand Felder an der Grundfläche des Gebäudes?
        private static bool FeindNahe(int spieler, int nummer)
        {
            int abstand = _abstand.Value;
            if (abstand <= 0) return false;
            Grundflaeche(nummer, out int x0, out int y0, out int x1, out int y1);

            int team = *(int*)(_basis + TeamRva + spieler * 4);
            byte* einheiten = _basis + EinheitenRva;
            int anzahl = *(int*)einheiten;
            for (int i = 1; i < anzahl; i++)
            {
                byte* e = einheiten + (long)i * EinheitBytes;
                if (*(short*)(e + 0x6E4) != 2) continue;
                int p = *(short*)(e + 0x6EE);
                if (p < 1 || p > 8 || p == spieler || *(int*)(_basis + TeamRva + p * 4) == team) continue;
                int x = *(short*)(e + 0x71C), y = *(short*)(e + 0x71E);
                int dx = Math.Max(0, Math.Max(x0 - x, x - x1));
                int dy = Math.Max(0, Math.Max(y0 - y, y - y1));
                if (Math.Max(dx, dy) < abstand) return true;
            }
            return false;
        }

        // umschließendes Rechteck der Kacheln des Gebäudes (gesucht im Umkreis des Ankerpunkts)
        private static void Grundflaeche(int nummer, out int x0, out int y0, out int x1, out int y1)
        {
            byte* g = _basis + GebaeudeRva + (long)nummer * GebaeudeBytes;
            int ax = *(short*)(g + 0x14A), ay = *(short*)(g + 0x14C);
            x0 = x1 = ax;
            y0 = y1 = ay;
            for (int y = Math.Max(0, ay - 16); y <= Math.Min(KartenSeite - 1, ay + 16); y++)
            {
                int zeile = *(int*)(_basis + ZeilenStartRva + y * 12);
                for (int x = Math.Max(0, ax - 16); x <= Math.Min(KartenSeite - 1, ax + 16); x++)
                {
                    if (_basis[KarteGueltigRva + y * KartenSeite + x] == 0) continue;
                    if (*(short*)(_basis + KachelGebaeudeRva + (long)(zeile + x) * 2) != nummer) continue;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            }
        }
    }
}
