// o_siege_tent_range – Zelte für Katapult/Tribock entstehen in Wurfweite.
// Idee wie UCP3 „Improved Siegeengines“ (Teil Zelte nach Reichweite; Monsterfish_), eigene Umsetzung nach
// daten\261208_RE_Belagerung.md (1.3): 0x1137C0 sucht für ein neues KI-Belagerungszelt einen Zeltpunkt über 0xEB690 (erster freier
// Punkt im Umkreis 200 um den Trupp-Anführer). Hook am Aufruf 0x113822 (patches.json): ist der Zeiger REICHFN gesetzt, ruft die
// Höhle Waehlen(Trupp, Bau-Kennung, x, y). Für Katapult (190) und Tribock (191) nimmt C# unter den freien Punkten
// (+0x18 == 0, +0x10 == 0, nicht der jetzige/vorige Punkt des Trupps +0x62C/+0x62E, ≤ 200 vom Anführer) den, dessen Abstand zur
// nächsten feindlichen Befestigung (Mauer, Tor, Turm, Torhaus) im Band [Weite − [Zelte] WeitenBand, Weite] liegt; bei mehreren
// den nächsten zum Anführer. Gibt es keinen, sucht das Spiel wie immer (0xEB690). Der Rest (Markieren, Bauen, Ingenieure) bleibt.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Fernzelte
    {
        internal static int Gewaehlt, Vanilla;
        internal static string Letzte = "";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WahlFn(int trupp, int kennung, int x, int y);
        private static byte* _b;
        private static WahlFn _wahl;
        private static ConfigEntry<int> _band;
        private static ConfigEntry<bool> _loggen;
        private static bool _fehler;
        private static int _zeilen;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _band = cfg.Bind("SiegeTents", "RangeBand", 12, "Tent for catapult/trebuchet: distance to the nearest enemy fortification between throw range minus this value and the throw range.");
            _loggen = cfg.Bind("SiegeTents", "RangeLog", false, "Write chosen tent points to the log (max 200 lines).");
            _wahl = Waehlen;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_wahl).ToInt64();
            Plugin.Log.LogInfo("[o_siege_tent_range] Tent points by throw range active.");
        }

        private static int Team(int p) => *(int*)(_b + 0x37EDF3C + p * 4);
        private static bool Feind(int selbst, int anderer) => anderer >= 1 && anderer <= 8 && anderer != selbst && Team(anderer) != Team(selbst);

        // Entfernungsmaß des Spiels (0xE15C0), wie SiegeTargeting
        private static int Entfernung(int x0, int y0, int x1, int y1)
        {
            int dx = Math.Abs(x1 - x0), dy = Math.Abs(y1 - y0);
            int lang = Math.Max(dx, dy), kurz = Math.Min(dx, dy);
            return lang == 0 ? 0 : kurz * 2 / 5 * kurz / lang + lang;
        }

        private static bool Befestigung(int kachel, int selbst)
        {
            int flags = *(int*)(_b + 0x48F71B0 + (long)kachel * 4);
            if ((flags & 0x100) != 0 && (flags & 0x2) == 0 && Feind(selbst, (_b[0x4E79D90 + kachel] & 7) + 1)) return true;
            if ((flags & 0x10000400) == 0) return false;
            int nr = *(short*)(_b + 0x4B6AA50 + (long)kachel * 2);
            if (nr <= 0) return false;
            byte* g = _b + 0x64CCBB0 + (long)nr * 0x32C;
            int typ = *(short*)(g + 0x12E);
            if (*(short*)(g + 0x12C) != 2) return false;
            if (!((typ >= 45 && typ <= 49) || typ == 60 || typ == 61 || (typ >= 74 && typ <= 78))) return false;
            return Feind(selbst, *(short*)(g + 0x132));
        }

        private static int Waehlen(int trupp, int kennung, int ax, int ay)
        {
            try
            {
                if (kennung != 190 && kennung != 191 && kennung != 358) return 0;
                byte* t = _b + 0x7CC6720 + (long)trupp * 0x688;
                int selbst = *(int*)(t + 0x2C);
                int weite = *(int*)(_b + 0x2DA8F0 + (kennung == 190 ? 2 : kennung == 191 ? 3 : 37) * 4) - 2;   // 37 = Feuerballiste (54 Felder), Index aus 0x18EB07/0x19B71D
                int unten = Math.Max(1, weite - Math.Max(0, _band.Value));
                int jetzt = *(short*)(t + 0x62C), vorher = *(short*)(t + 0x62E);
                int anzahl = Math.Min(*(int*)(_b + 0x2EA9464), 1999);
                // feindliche Befestigungskacheln im Umkreis 200 + Weite um den Anführer
                int r = 200 + weite;
                var ziele = new List<(int X, int Y)>();
                for (int y = Math.Max(0, ay - r); y <= Math.Min(799, ay + r); y++)
                {
                    int zeile = *(int*)(_b + 0x402FF2C + y * 12);
                    byte* gueltig = _b + 0x3A11EA4 + y * 800;
                    for (int x = Math.Max(0, ax - r); x <= Math.Min(799, ax + r); x++)
                        if (gueltig[x] != 0 && Befestigung(zeile + x, selbst)) ziele.Add((x, y));
                }
                if (ziele.Count == 0) { Vanilla++; return 0; }
                int best = 0, bestA = int.MaxValue, bestD = 0;
                for (int i = 1; i <= anzahl; i++)
                {
                    byte* p = _b + 0x2EA946C + (long)i * 0x20;
                    if (*(int*)(p + 0x18) != 0 || *(int*)(p + 0x10) != 0 || i == jetzt || i == vorher) continue;
                    int px = *(int*)p, py = *(int*)(p + 4);
                    int a = Entfernung(ax, ay, px, py);
                    if (a > 200 || a >= bestA) continue;
                    int dmin = int.MaxValue;
                    foreach (var z in ziele) { int d = Entfernung(px, py, z.X, z.Y); if (d < dmin) dmin = d; if (dmin < unten) break; }
                    if (dmin < unten || dmin > weite) continue;
                    best = i; bestA = a; bestD = dmin;
                }
                if (best == 0) { Vanilla++; return 0; }
                Gewaehlt++;
                Letzte = $"Troop group {trupp} id {kennung} point {best} distance to fortification {bestD} (range {weite}) leader {bestA}";
                if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo("[o_siege_tent_range] " + Letzte); }
                return best;
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_siege_tent_range] " + ex); }
                return 0;
            }
        }
    }
}
