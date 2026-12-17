// o_horsearcher_rally_shoot – berittene Bogenschützen schießen auf dem Weg zum Sammelpunkt.
// Idee wie UCP3 „Smarter Recruits“ (Monsterfish_), eigene Umsetzung nach der Beschreibung und der DE-Recherche
// daten\261208_RE_Rekruten_AttackMove.md: Pferdebogenschütze (Typ 74, Funktion 0x16E440) läuft frisch rekrutiert im
// Befehlszustand 0x69 zum Sammelpunkt; diesem Zweig fehlt das Schießen aus dem Sattel. Im Laufzustand 0x65 schießt er.
// Hier (C# im Simulationstakt): Pferdebogenschütze in 0x69 → 0x918 = 0x65 (Laufziel bleibt der Sammelpunkt) und
// Rekrutenmerker +0x708 = 1, damit er nach der Ankunft wie Vanilla am Sammelpunkt wartet. Gilt für alle Spieler.
using System;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Pferdebogen
    {
        internal static int Umgestellt;
        private static byte* _b;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            SimTakt.Anmelden("pferdebogen", Takt, "o_horsearcher_rally_shoot");
        }

        private static void Takt(int takt)
        {
            if (takt % 4 != 1) return;
            try
            {
                byte* ein = _b + 0x67E8400;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (*(short*)(e + 0x6E6) != 74 || *(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x918) != 0x69) continue;
                    *(short*)(e + 0x918) = 0x65;
                    *(short*)(e + 0x708) = 1;
                    Umgestellt++;
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_horsearcher_rally_shoot] " + ex); }
            }
        }
    }
}
