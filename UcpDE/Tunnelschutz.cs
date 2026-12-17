// o_tunneler_protect – grabende Tunnelgräber nehmen keinen Schaden.
// Idee wie UCP3 „Improved Tunnelers“ („Diggers are left alone“; Monsterfish_), eigene Umsetzung nur nach der Beschreibung:
// Tunnelgräber (Einheitentyp 5, Funktion 0x12E400) graben ihren Eingang im Befehlszustand +0x918 = 8 und legen ihn in 109 an;
// danach sind sie unter der Erde. Solange einer in 8 oder 109 steht, setzt C# im Simulationstakt seine Lebenspunkte
// (+0xA20) jeden Takt auf das Maximum (+0xA24). Gilt für alle Spieler. Kein nativer Eingriff.
using System;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Tunnelschutz
    {
        internal static int Geschuetzt;
        private static byte* _b;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            SimTakt.Anmelden("tunnelschutz", Takt, "o_tunneler_protect");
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
                    if (*(short*)(e + 0x6E6) != 5 || *(short*)(e + 0x6E4) != 2) continue;
                    short befehl = *(short*)(e + 0x918);
                    if (befehl != 8 && befehl != 109) continue;
                    int max = *(int*)(e + 0xA24);
                    if (max > 0 && *(int*)(e + 0xA20) < max) { *(int*)(e + 0xA20) = max; Geschuetzt++; }
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tunneler_protect] " + ex); }
            }
        }
    }
}
