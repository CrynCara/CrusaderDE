// o_siege_tent_spots_free – Zeltplätze der KI werden wieder frei.
// Idee wie UCP3 „Improved Siegeengines“ (Monsterfish_), eigene Umsetzung nach der Beschreibung und der DE-Recherche
// daten\261208_RE_Belagerung.md: Zeltpunkt-Liste ab 0x2EA946C + i·0x20 (i = 1 … Anzahl 0x2EA9464): +0x00 X, +0x04 Y,
// +0x10 Trupp, +0x14 Trupp-UID, +0x18 Zustand (3 = benutzt). 0x1137C0 setzt beim Vergeben Zustand 3, nichts setzt ihn
// zurück; die Suche 0xEB690 nimmt nur Zustand 0 → in langen Spielen wandern die Zelte immer weiter nach außen.
// Hier (C#, alle 100 Takte): Punkt mit Zustand 3 wird frei (Zustand/Trupp/UID = 0), wenn sein Trupp weg ist (Trupps
// 0x7CC6720 + t·0x688: UID +0x34, Mitglieder +0x5C), die 3×3 Kacheln leer sind (kein Gebäude, keine Einheit 0x4C559B0) und
// kein feindlicher Soldat näher als [Zelte] FeindAbstand steht.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Zeltplaetze
    {
        internal static int Freigegeben;
        private const int ListeRva = 0x2EA946C, AnzahlRva = 0x2EA9464, TruppRva = 0x7CC6720, TruppBytes = 0x688;
        private static readonly HashSet<int> Soldaten = new HashSet<int> { 22, 23, 24, 25, 26, 27, 28, 37, 55, 70, 71, 72, 73, 74, 75, 76 };
        private static byte* _b;
        private static ConfigEntry<int> _abstand;
        private static ConfigEntry<bool> _loggen;
        private static bool _fehler;
        private static int _zeilen;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _abstand = cfg.Bind("SiegeTents", "EnemyDistance", 15, "A tent spot is only freed if no enemy soldier is closer (tiles).");
            _loggen = cfg.Bind("SiegeTents", "Log", false, "Write released tent spots to the log (max 200 lines).");
            SimTakt.Anmelden("zeltplaetze", Takt, "o_siege_tent_spots_free");
        }

        private static void Takt(int takt)
        {
            if (takt % 100 != 37) return;
            try
            {
                int anzahl = Math.Min(*(int*)(_b + AnzahlRva), 1999);
                for (int i = 1; i <= anzahl; i++)
                {
                    int* p = (int*)(_b + ListeRva + (long)i * 0x20);
                    if (p[6] != 3) continue;
                    int trupp = p[4], uid = p[5];
                    if (trupp > 0 && trupp < 1251)
                    {
                        byte* t = _b + TruppRva + (long)trupp * TruppBytes;
                        if (*(int*)(t + 0x34) == uid && *(short*)(t + 0x5C) > 0) continue;   // Trupp lebt noch
                    }
                    int x = p[0], y = p[1];
                    if (!Leer(x, y) || FeindNah(x, y)) continue;
                    p[6] = 0; p[4] = 0; p[5] = 0;
                    Freigegeben++;
                    if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_siege_tent_spots_free] tent spot {i} at {x},{y} free again"); }
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_siege_tent_spots_free] " + ex); }
            }
        }

        private static bool Leer(int x, int y)
        {
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                {
                    int kx = x + ox, ky = y + oy;
                    if ((uint)kx >= 800 || (uint)ky >= 800 || _b[0x3A11EA4 + ky * 800 + kx] == 0) return false;
                    int k = *(int*)(_b + 0x402FF2C + ky * 12) + kx;
                    if (*(short*)(_b + 0x4B6AA50 + (long)k * 2) != 0) return false;
                    if ((*(int*)(_b + 0x48F71B0 + (long)k * 4) & 0x10000400) != 0) return false;
                    if (*(short*)(_b + 0x4C559B0 + (long)k * 2) != 0) return false;
                }
            return true;
        }

        // Besitzer des Platzes ist unbekannt → jeder Soldat irgendeines Spielers in der Nähe sperrt (vorsichtig)
        private static bool FeindNah(int x, int y)
        {
            int r = Math.Max(0, _abstand.Value);
            byte* ein = _b + 0x67E8400;
            int n = Math.Min(*(int*)ein, 0x4000);
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (*(short*)(e + 0x6E4) != 2 || !Soldaten.Contains(*(short*)(e + 0x6E6))) continue;
                if (Math.Abs(*(short*)(e + 0x71C) - x) <= r && Math.Abs(*(short*)(e + 0x71E) - y) <= r) return true;
            }
            return false;
        }
    }
}
