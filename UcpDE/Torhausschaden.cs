// o_gatehouse_ranged_damage – weniger Fernkampfschaden für Truppen auf großen Torhäusern.
// Idee wie UCP3 „Gatehouse Fixes“ (Monsterfish/Krarilotus), eigene Umsetzung nach der Beschreibung und der DE-Recherche
// daten\261208_RE_Gebaeude_Torhaus.md: SE-Ereignis OnUnitTakeProjectileDamageEx (Pre, Damage änderbar). Steht die getroffene
// Einheit auf einer Kachel eines großen Torhauses (Gebäude je Kachel 0x4B6AA50, Typ 45), wird der Schaden auf
// [Torhaus] FernkampfSchadenProzent gesetzt (aufgerundet, mindestens 1). Kein nativer Eingriff.
using System;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using R3;

namespace UcpDE
{
    internal static unsafe class Torhausschaden
    {
        internal static int Gemindert;
        private static byte* _b;
        private static ConfigEntry<int> _prozent;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _prozent = cfg.Bind("Gatehouse", "RangedDamagePercent", 50, "Percentage of ranged damage that troops on large gatehouses receive (type 45; game 100).");
            Anmelden();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Anmelden()
        {
            SHCDESE.EventAPI.UnitR3EventHooks.OnUnitTakeProjectileDamageEx.Observable.Subscribe(Treffer);
            Plugin.Log.LogInfo($"[o_gatehouse_ranged_damage] active: {_prozent.Value} % ranged damage on large gatehouses.");
        }

        private static void Treffer(SHCDESE.EventAPI.Units.UnitTakeDamageByProjectileExEventArgs a)
        {
            try
            {
                int nr = a.AttackedUnitId;
                if (nr <= 0 || nr >= 0x4000 || a.Damage <= 0) return;
                byte* e = _b + 0x67E8400 + (long)nr * 0x490;
                int kachel = *(int*)(e + 0x72C);
                if (kachel <= 0 || kachel >= 0x4E520) return;
                int g = *(short*)(_b + 0x4B6AA50 + (long)kachel * 2);
                if (g <= 0 || *(short*)(_b + 0x64CCBB0 + (long)g * 0x32C + 0x12E) != 45) return;
                int p = Math.Max(0, Math.Min(100, _prozent.Value));
                a.Damage = Math.Max(1, (a.Damage * p + 99) / 100);
                Gemindert++;
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_gatehouse_ranged_damage] " + ex); }
            }
        }
    }
}
