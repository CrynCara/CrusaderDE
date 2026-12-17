// o_random_seed – fester Zufallsstartwert für nachstellbare Spiele (UCP2 o_seed_modification, eigene Umsetzung).
// DE: Spiel-Zufall = Objekt 0x856A6D0 (Startwert +4, 20 000 Zahlen ab +8, Zeiger +0x9C48/+0x9C4C), aufgebaut von 0x8600
// (srand(Startwert) 0x1DED20, dann rand() 0x1DECF4 × 20 000). Der Missionsaufbau 0x94350 setzt +4 = 0x1E240 und ruft 0x8600;
// 0x87880 kann vorher nach Uhrzeit neu würfeln (0x7DD0).
// Hier: beim ersten Simulationstakt jeder Mission den gerade gültigen Startwert ins Log schreiben; ist [Zufall] Startwert ≠ 0,
// diesen setzen und die Tabelle über 0x8600 neu aufbauen. Nur für Einzelspieler/Tests gedacht.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Zufall
    {
        internal static int LetzterStartwert, Gesetzt;
        private const int ObjektRva = 0x856A6D0, AufbauRva = 0x8600;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void AufbauFn(IntPtr objekt);
        private static byte* _b;
        private static AufbauFn _aufbau;
        private static ConfigEntry<int> _startwert;
        private static int _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _startwert = cfg.Bind("RandomSeed", "Seed", 0, "Fixed random seed for every mission (0 = as in the game). The valid value is written to the log at mission start.");
            _aufbau = (AufbauFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + AufbauRva), typeof(AufbauFn));
            if (_startwert.Value != 0)
            {
                // 0x95144: JNZ 0x9514D → JMP: auch beim Laden einer Gefechtskarte der feste Startwert 0x1E240 statt der Uhrzeit (0x8690).
                // Davon hängt u. a. ab, welche Burg jede KI baut.
                int* s = (int*)(_b + 0x95144);
                if ((*s & 0xFFFF) == 0x0775) Plugin.Schreiben32(s, (*s & ~0xFF) | 0xEB);
                else Plugin.Log.LogWarning("[o_random_seed] 0x95144 unexpected, loading stays random.");
                new HarmonyLib.Harmony("xcara.ucpde.zufall").Patch(HarmonyLib.AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.SetMPRandSeed)),
                    prefix: new HarmonyLib.HarmonyMethod(typeof(Zufall), nameof(Vorgabe)) { priority = HarmonyLib.Priority.First });
            }
            SimTakt.Anmelden("zufall", Takt, "o_random_seed");
        }

        // gleich beim Start setzen (nur Gefecht im Einzelspieler), nicht erst im ersten Takt
        private static void Vorgabe(ref int seed)
        {
            if (*(int*)(_b + 0x8574B90) == 0x63) seed = _startwert.Value;
        }

        private static void Takt(int takt)
        {
            bool neu = takt < _letzterTakt;
            _letzterTakt = takt;
            if (!neu) return;
            try
            {
                int* obj = (int*)(_b + ObjektRva);
                LetzterStartwert = obj[1];
                int soll = _startwert.Value;
                if (soll != 0 && obj[1] != soll)
                {
                    obj[1] = soll;
                    _aufbau(new IntPtr(obj));
                    Gesetzt++;
                }
                Plugin.Log.LogInfo($"[o_random_seed] mission start: seed {LetzterStartwert}" + (soll != 0 ? $" → set {soll}" : ""));
            }
            catch (Exception e) { Plugin.Log.LogError("[o_random_seed] " + e.Message); }
        }
    }
}
