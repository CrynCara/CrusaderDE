// o_firemen_spread – Feuerwehrleute verteilen sich auf mehrere Brände.
// Idee wie UCP3 „Smarter Buildings“ (Monsterfish_), eigene Umsetzung nur nach der Funktionsbeschreibung.
//
// Spiel: Der Feuerwehrmann (Einheitentyp 53, Funktion 0x159C30) fragt 0xB8F40 (Gebäudeverwaltung, Einheit) nach einem Brand:
//   das nächste brennende (+0x31A ≠ 0), lebende (+0x12C ∉ {0, 3}) Gebäude seines Teams, erreichbar (0xE2610), Entfernungsmaß
//   0x79C0 < 1000. Er merkt es sich in +0x9F6 (Nummer) und +0x9F8 (GlobalId). Alle laufen so zum selben, nächsten Brand.
// Hier: Hook am Anfang von 0xB8F40 (patches.json); ist der Zeiger im Datenblock FEUERFN gesetzt, springt die Höhle in
//   Wahl(). Die fragt zuerst das Original (Trampolin) – liefert es 0, bleibt es dabei. Sonst Bewertung aller Brände des
//   Teams: Kachelabstand zum Feuerwehrmann + [Feuerwehr] AufschlagJeMann × (andere Feuerwehrleute, die schon dorthin
//   unterwegs sind), nur Brände bis Abstand des nächsten + [Feuerwehr] Umweg, erreichbar. Der beste gewinnt.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Feuerwehr
    {
        internal static int Gefragt, Umgelenkt;

        private const int EinheitenRva = 0x67E8400, EinheitBytes = 0x490;
        private const int GebaeudeRva = 0x64CCBB0, GebaeudeBytes = 0x32C;
        private const int ZeilenRva = 0x402FF2C, GebietRva = 0x50EC690, GueltigRva = 0x3A11EA4, TeamRva = 0x37EDF3C;
        private const int NavRva = 0xE2610, PfRva = 0x60AD660, Feuerwehrmann = 53;
        private const int FunktionRva = 0xB8F40;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WahlFn(IntPtr gebaeude, int einheit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NavFn(IntPtr pf, int besitzer, int von, int nach, int null5);

        private static byte* _b;
        private static WahlFn _rueckruf, _original;
        private static NavFn _nav;
        private static ConfigEntry<int> _aufschlag, _umweg;
        private static ConfigEntry<bool> _loggen;
        private static bool _fehler;
        private static int _zeilen, _diag;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _aufschlag = cfg.Bind("Firemen", "PenaltyPerFireman", 12, "A fire counts this many tiles farther away for each fireman already on the way there.");
            _umweg = cfg.Bind("Firemen", "MaxDetour", 40, "Only fires at most this many tiles farther than the nearest one are considered.");
            _loggen = cfg.Bind("Firemen", "Log", false, "Write redirected firemen to the log (max 200 lines).");
            byte* stelle = _b + FunktionRva;
            if (stelle[0] != 0xE9) { Plugin.Log.LogError("[o_firemen_spread] Hook at 0xB8F40 missing."); return; }
            byte* hoehle = stelle + 5 + *(int*)(stelle + 1);
            if (hoehle[0] != 0x48 || hoehle[1] != 0x8B || hoehle[14] != 0x48) { Plugin.Log.LogError("[o_firemen_spread] Code cave unexpected."); return; }
            _original = (WahlFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(hoehle + 14), typeof(WahlFn));
            _nav = (NavFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + NavRva), typeof(NavFn));
            _rueckruf = Wahl;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_rueckruf).ToInt64();
            Plugin.Log.LogInfo("[o_firemen_spread] Firemen spread across several fires.");
        }

        private static int Wahl(IntPtr gebaeude, int einheit)
        {
            int naechster = _original(gebaeude, einheit);
            if (naechster <= 0) return naechster;
            try
            {
                Gefragt++;
                byte* e = _b + EinheitenRva + (long)einheit * EinheitBytes;
                int besitzer = *(short*)(e + 0x6EE);
                int team = *(int*)(_b + TeamRva + besitzer * 4);
                int ux = *(short*)(e + 0x71C), uy = *(short*)(e + 0x71E);
                int kachel = *(int*)(e + 0x72C);
                if (kachel <= 0) return naechster;
                int vonGebiet = *(short*)(_b + GebietRva + (long)kachel * 2);
                byte* gb = _b + GebaeudeRva;
                int anzahl = *(int*)(gb + 0x50);
                int dNaechster = Abstand(gb, naechster, ux, uy);

                int beste = naechster, besteWertung = dNaechster + _aufschlag.Value * Unterwegs(naechster, einheit);
                var diag = _loggen.Value && _diag < 30 ? new System.Text.StringBuilder() : null;
                if (diag != null) diag.Append($"Fireman {einheit} at {ux},{uy}: nearest {naechster} (d {dNaechster}, score {besteWertung})");
                for (int i = 1; i < anzahl; i++)
                {
                    if (i == naechster) continue;
                    byte* g = gb + (long)i * GebaeudeBytes;
                    short zustand = *(short*)(g + 0x12C);
                    int eigner = *(short*)(g + 0x132);
                    if (*(short*)(g + 0x31A) != 0) diag?.Append($"; [{i} Z{zustand} E{eigner} T{(eigner >= 0 && eigner <= 8 ? *(int*)(_b + TeamRva + eigner * 4) : -9)}/{team}]");
                    if (zustand == 0 || zustand == 3 || *(short*)(g + 0x31A) == 0) continue;
                    if (eigner < 0 || eigner > 8 || *(int*)(_b + TeamRva + eigner * 4) != team) continue;
                    int d = Abstand(gb, i, ux, uy);
                    int wertung = d + _aufschlag.Value * Unterwegs(i, einheit);
                    diag?.Append($"; Fire {i} d {d} S {wertung}");
                    if (d > dNaechster + _umweg.Value) continue;
                    if (wertung >= besteWertung) continue;
                    int bx = *(short*)(g + 0x15A), by = *(short*)(g + 0x15C);
                    if ((uint)bx >= 800 || (uint)by >= 800 || _b[GueltigRva + by * 800 + bx] == 0) continue;
                    int ziel = *(int*)(_b + ZeilenRva + by * 12) + bx;
                    int nachGebiet = *(short*)(_b + GebietRva + (long)ziel * 2);
                    if (_nav(new IntPtr(_b + PfRva), besitzer, vonGebiet, nachGebiet, 0) == 0) { diag?.Append(" unreachable"); continue; }
                    beste = i; besteWertung = wertung;
                }
                if (diag != null) { _diag++; Plugin.Log.LogInfo("[o_firemen_spread] " + diag + " -> " + beste); }
                if (beste != naechster)
                {
                    Umgelenkt++;
                    if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_firemen_spread] Fireman {einheit} (player {besitzer}): fire {beste} instead of {naechster}"); }
                }
                return beste;
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_firemen_spread] " + ex); }
                return naechster;
            }
        }

        // Kachelabstand Feuerwehrmann – Gebäudemitte (+0x15A/+0x15C)
        private static int Abstand(byte* gb, int nr, int ux, int uy)
        {
            byte* g = gb + (long)nr * GebaeudeBytes;
            return Math.Max(Math.Abs(*(short*)(g + 0x15A) - ux), Math.Abs(*(short*)(g + 0x15C) - uy));
        }

        // andere lebende Feuerwehrleute, die diesen Brand (+0x9F6, GlobalId +0x9F8) schon gewählt haben
        private static int Unterwegs(int nr, int ausser)
        {
            byte* ein = _b + EinheitenRva;
            int n = Math.Min(*(int*)ein, 0x4000), zahl = 0;
            int gid = *(int*)(_b + GebaeudeRva + (long)nr * GebaeudeBytes + 0x134);
            for (int i = 1; i < n; i++)
            {
                if (i == ausser) continue;
                byte* e = ein + (long)i * EinheitBytes;
                if (*(short*)(e + 0x6E6) != Feuerwehrmann || *(short*)(e + 0x6E4) != 2) continue;
                if (*(short*)(e + 0x9F6) == nr && *(int*)(e + 0x9F8) == gid) zahl++;
            }
            return zahl;
        }
    }
}
