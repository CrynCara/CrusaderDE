// UcpDE 0.11.0 – Funktionen, die jetzt über APIShared-Schnittstellen laufen statt über eigene Bytes
// (Abgleich daten\261207_APIShared_Abgleich.md, U2–U4, U6):
//   ai_raid_tunnelers (Teil Trupp-Zuordnung) → AiRaidAdmission (Tunnelgräber wie Schwertkämpfer im Nahkampf-Raubtrupp)
//   c_no_chicken                             → ChickenPopulationModifiers (Zielwert 0 je Spieler)
//   o_freetrader                             → ConstructionCostModifiers (Marktplatz: Holz 0)
//   Aufgerufene Spielfunktionen               → NativeSiteRegistry CallOnly
// Diese Datei hat als einzige eine harte Abhängigkeit auf APIShared/SHCDESE; jede Methode fängt fehlende Typen selbst ab.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using APIShared;
using APIShared.Buildings;
using APIShared.Presentation;
using APIShared.Modifiers;
using APIShared.NativeSites;
using APIShared.Units.AiMilitary;
using APIShared.Wildlife;
using SHCDESE.Interop;

namespace UcpDE
{
    internal static class ApiBausteine
    {
        private const string Owner = "xcara.ucpde";

        // Unity-Thread, beim Start (vor der ersten Mission)
        internal static void TunnelgraeberRaub(Func<bool> an)
        {
            try { TunnelgraeberRaubKern(an); }
            catch (Exception e) { Plugin.Log.LogError("[ai_raid_tunnelers] AiRaidAdmission not usable: " + e.Message); }
        }

        internal static bool TunnelgraeberAngemeldet;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TunnelgraeberRaubKern(Func<bool> an)
        {
            TunnelgraeberAngemeldet = AiRaidAdmission.TryRegister(Owner, "raid-tunnelers", eChimps.CHIMP_TYPE_TUNNELER, AiRaidProfile.Melee, an, out string grund);
            if (TunnelgraeberAngemeldet)
                Plugin.Log.LogInfo("[ai_raid_tunnelers] AiRaidAdmission registered (tunneler -> melee raid troop).");
            else
                Plugin.Log.LogError("[ai_raid_tunnelers] AiRaidAdmission rejected: " + grund);
        }

        // Unity-Thread, beim Start: Strongholdify-Liefermenge (fester Produktionsbonus 0 statt Crusaders 50 Prozentpunkte)
        internal static void LiefermengeStronghold()
        {
            try { LiefermengeKern(); }
            catch (Exception e) { Plugin.Log.LogError("[o_shfy_resourcequantity] WorkerProductionModifiers not usable: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LiefermengeKern()
        {
            if (!APIShared.Economy.WorkerProductionModifiers.TryRegister(Owner, "shfy-resourcequantity", out var h, out string grund))
            { Plugin.Log.LogError("[o_shfy_resourcequantity] rejected: " + grund); return; }
            h.SetProfile(new APIShared.Economy.WorkerProductionProfile(
                new Dictionary<eChimps, APIShared.Economy.WorkerProductionValues>(),
                fixedBonusPercent: ValueModifierContribution.FixedValue(0)));
            Plugin.Log.LogInfo("[o_shfy_resourcequantity] WorkerProductionModifiers: fixed bonus 0 (Stronghold delivery amount).");
        }

        // Unity-Thread, beim Start (vor der ersten Mission)
        internal static void KeineHuehner(bool an)
        {
            try { KeineHuehnerKern(an); }
            catch (Exception e) { Plugin.Log.LogError("[c_no_chicken] ChickenPopulationModifiers not usable: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void KeineHuehnerKern(bool an)
        {
            if (!ChickenPopulationModifiers.TryRegister(Owner, "no-chickens", _ => ValueModifierContribution.FixedValue(0), out ChickenPopulationModifierHandle h, out string grund))
            {
                Plugin.Log.LogError("[c_no_chicken] ChickenPopulationModifiers rejected: " + grund);
                return;
            }
            h.SetEnabled(an);
            Plugin.Log.LogInfo("[c_no_chicken] ChickenPopulationModifiers registered, target value 0, " + (an ? "on" : "off") + ".");
        }

        // Unity-Thread, nach der nativen Bereitschaft: APIShared-Rückruf vor dem Rendern, wiederholt bis es klappt
        // Spielfunktionen, die UcpDE nur aufruft (CallOnly, verträgt sich mit allen anderen Modi)
        internal static void AufrufeAnmelden()
        {
            try { AufrufeKern(); }
            catch (Exception e) { Plugin.Log.LogWarning("CallOnly registration not possible: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AufrufeKern()
        {
            var stellen = new (string Id, int Rva)[]
            {
                ("call-add-goods", 0xB58B0),      // o_start_resources: Waren einbuchen
                ("call-ai-buy-goods", 0x29650),   // ai_repair: KI kauft am Markt
                ("call-repair", 0xD5030),         // ai_repair: Reparatur
                ("call-subtract-goods", 0xB7D80), // ai_repair: Goldanteil abbuchen
            };
            int ok = 0;
            foreach (var s in stellen)
            {
                var r = NativeSiteRegistry.Register(Owner, s.Id, new[] { new NativeSiteSpan(s.Rva, 1, NativeSiteMode.CallOnly) });
                if (r.Succeeded) ok++;
                else Plugin.Log.LogWarning($"CallOnly {s.Id} 0x{s.Rva:X}: {r.Status} {r.Conflict}");
            }
            Plugin.Log.LogInfo($"CallOnly registered: {ok}/{stellen.Length} called game functions.");
        }
    }
}
