// o_oil_ground_only – Öl wird nur auf Boden gegossen.
// Idee wie UCP3 „Improved Siegeengines“ (Teil Öl nur auf Boden; Monsterfish_), eigene Umsetzung nach
// daten\261208_RE_Belagerung.md (3): Der Ingenieur mit Öltopf (Typ 30) gießt im Befehlszustand +0x918 = 0xA; das Ziel steht in
// +0xA40/+0xA42, der Topf fliegt erst bei Bild 7 (0x14D198). Vorher prüft C# jeden Simulationstakt die Zielkachel:
// keine gültige Kachel, Mauer (Flag 0x100), Gebäude (Flags 0x10000400 oder Gebäude auf der Kachel) → die nächste freie
// Bodenkachel auf der Linie Ziel → Ingenieur wird das neue Ziel; gibt es keine, bricht er ab (Zustand 0xB = neue Zielsuche,
// +0x9F4 = 3, Bild 0, Ziel = eigener Standort; der Topf bleibt voll).
using System;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Oel
    {
        internal static int Verlegt, Abgebrochen;
        private static byte* _b;
        private static ConfigEntry<bool> _loggen;
        private static bool _fehler;
        private static int _zeilen;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _loggen = cfg.Bind("Oil", "Log", false, "Write relocated/aborted oil throws to the log (max 200 lines).");
            SimTakt.Anmelden("oel", Takt, "o_oil_ground_only");
        }

        // auch vom Abnahmetest benutzt
        internal static bool Boden(int x, int y)
        {
            if ((uint)x >= 800 || (uint)y >= 800 || _b[0x3A11EA4 + y * 800 + x] == 0) return false;
            int t = *(int*)(_b + 0x402FF2C + y * 12) + x;
            if ((*(int*)(_b + 0x48F71B0 + (long)t * 4) & 0x10000500) != 0) return false;
            return *(short*)(_b + 0x4B6AA50 + (long)t * 2) == 0;
        }

        private static void Takt(int takt)
        {
            try
            {
                byte* ein = _b + 0x67E8400;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (*(short*)(e + 0x6E6) != 30 || *(short*)(e + 0x918) != 0xA || *(short*)(e + 0x6E4) != 2) continue;
                    int zx = *(short*)(e + 0xA40), zy = *(short*)(e + 0xA42);
                    if (Boden(zx, zy)) continue;
                    int ex = *(short*)(e + 0x71C), ey = *(short*)(e + 0x71E);
                    int d = Math.Max(Math.Abs(ex - zx), Math.Abs(ey - zy));
                    bool gefunden = false;
                    for (int k = 1; k < d; k++)
                    {
                        int x = zx + (ex - zx) * k / d, y = zy + (ey - zy) * k / d;
                        if (Math.Max(Math.Abs(ex - x), Math.Abs(ey - y)) < 1) break;
                        if (!Boden(x, y)) continue;
                        *(short*)(e + 0xA40) = (short)x; *(short*)(e + 0xA42) = (short)y;
                        gefunden = true; Verlegt++;
                        if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_oil_ground_only] engineer {i}: target {zx},{zy} -> {x},{y}"); }
                        break;
                    }
                    if (gefunden) continue;
                    *(short*)(e + 0x918) = 0xB;
                    *(short*)(e + 0x9F4) = 3;
                    *(int*)(e + 0x908) = 0;
                    *(short*)(e + 0xA40) = (short)ex; *(short*)(e + 0xA42) = (short)ey;
                    Abgebrochen++;
                    if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_oil_ground_only] engineer {i}: target {zx},{zy} not ground, aborted"); }
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_oil_ground_only] " + ex); }
            }
        }
    }
}
