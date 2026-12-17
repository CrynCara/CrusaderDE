// o_farm_soil_red – schlechter Farmboden wird in der Bauvorschau rot.
// Idee wie UCP3 „Smarter Buildings“ (Teil Farmboden), eigene Umsetzung nach daten\261208_RE_Gebaeude_Torhaus.md (A1):
// Der Bauplatzprüfer 0x77E60 sperrt einen Hof, wenn eine Kachel nicht fruchtbar ist (Logic2 0x4A312B0 ohne 0x01/0x10/0x80),
// die Vorschau 0x5DD70 färbt diese Kacheln aber nicht rot – man sieht nicht, welche Kachel stört.
// Hier (nur Anzeige, Unity-Thread): Harmony-Prefix auf GameMap.processTestMap. Solange ein Hof gesetzt wird
// (MainControls CurrentAction 5, CurrentSubAction 70–73 = Weizen/Hopfen/Äpfel/Milch), bekommt jedes Kachel-Element der
// Vorschau mit Farbe 62 (Vorschau ok) die Farbe 55 (rot), wenn seine Kachel nicht fruchtbar ist und Flag 0x100000 fehlt.
// Kein Spielzustand wird verändert → Mehrspieler-sicher.
using System;
using HarmonyLib;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Farmboden
    {
        internal static int Gefaerbt;
        private static byte* _b;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            var h = new Harmony("xcara.ucpde.farmboden");
            h.Patch(AccessTools.Method(typeof(GameMap), nameof(GameMap.processTestMap)), prefix: new HarmonyMethod(typeof(Farmboden), nameof(Prefix)));
            Plugin.Log.LogInfo("[o_farm_soil_red] active.");
        }

        private static bool IstHof()
        {
            var mc = MainControls.instance;
            if (mc == null || mc.CurrentAction != 5) return false;
            int sub = mc.CurrentSubAction;
            return sub >= 70 && sub <= 73;
        }

        // auch vom Abnahmetest aufgerufen
        internal static int Faerben(short[] sourceMap, int numElements)
        {
            int n = 0;
            if (sourceMap == null) return 0;
            if (numElements < 0) { numElements = 0; while (numElements * 21 < sourceMap.Length && sourceMap[numElements * 21] >= 0) numElements++; }
            for (int j = 0; j < numElements && j * 21 + 7 < sourceMap.Length; j++)
            {
                if (sourceMap[j * 21] != 0 || sourceMap[j * 21 + 7] != 62) continue;
                int x = sourceMap[j * 21 + 1], y = sourceMap[j * 21 + 2];
                if ((uint)x >= 800 || (uint)y >= 800) continue;
                int t = *(int*)(_b + 0x402FF2C + y * 12) + x;
                if ((_b[0x4A312B0 + t] & 0x91) != 0) continue;
                if ((*(int*)(_b + 0x48F71B0 + (long)t * 4) & 0x100000) != 0) continue;
                sourceMap[j * 21 + 7] = 55;
                n++;
            }
            Gefaerbt += n;
            return n;
        }

        private static void Prefix(short[] sourceMap, int numElements)
        {
            try
            {
                if (IstHof()) Faerben(sourceMap, numElements);
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_farm_soil_red] " + ex); }
            }
        }
    }
}
