// ai_storage_max – Höchstbestand je einzelner Ware der KI (lordjson-Block "aictactics": MaxHops, MaxIron, MaxPitch, MaxBows, MaxCrossbows,
// MaxSpears, MaxPikes, MaxMaces, MaxSwords, MaxLeatherArmor, MaxMetalArmor). Darüber verkauft sie den Rest. Fehlt ein Feld: wie im Spiel.
// Eigener Nachbau der aic-tactics-Felder (nur Anleitung gelesen) über APIShared AiMarketSellPolicies – kein eigener Eingriff im Spielcode.
// Grundlage daten\261210_RE_Lager_Mauersturm_Sammeln.md (1): Die Grenze kommt fertig berechnet; wir ersetzen nur den Höchstwert darin.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using APIShared.Economy;

namespace UcpDE
{
    internal static unsafe class KiLager
    {
        internal static int Geaendert;
        private static readonly Dictionary<int, string> Feld = new Dictionary<int, string>
        {
            { 3, "MaxHops" }, { 6, "MaxIron" }, { 7, "MaxPitch" }, { 17, "MaxBows" }, { 18, "MaxCrossbows" }, { 19, "MaxSpears" }, { 20, "MaxPikes" },
            { 21, "MaxMaces" }, { 22, "MaxSwords" }, { 23, "MaxLeatherArmor" }, { 24, "MaxMetalArmor" }
        };

        internal static void Starten(IntPtr basis)
        {
            KiBurgring.Starten(basis);
            Anmelden();
            SimTakt.Anmelden("kilager", KiTaktik.Takt, "ai_storage_max");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Anmelden()
        {
            if (!AiMarketSellPolicies.TryRegister("xcara.ucpde", "storage-max", 0, out var reg, out string grund, Grenze))
            { Plugin.Log.LogError("[ai_storage_max] not registered: " + grund); return; }
            reg.SetEnabled(true);
            Plugin.Log.LogInfo("[ai_storage_max] registered with the AI sale hook (APIShared AiMarketSellPolicies).");
        }

        private static void Grenze(AiMarketSellReserveContext c)
        {
            int p = c.PlayerId, w = c.Good;
            if (p < 1 || p > 8 || !Feld.TryGetValue(w, out string feld)) return;
            var block = KiTaktik.Block(p);
            if (block == null || !block.TryGetValue(feld, out string text) || !long.TryParse(text, out long max) || max < 0) return;
            byte* s = KiBurgring.Spieler(p);
            int ch = *(int*)(s + 0x2300);
            if (ch <= 0) return;
            byte* a = KiBurgring.B + 0x404C950 + (long)(ch - 1) * 0x5E4;
            for (int i = 0; i < 15; i++) if (*(int*)(a + 0xD8 + i * 4) == w && *(int*)(s + 0x4FD0 + w * 4) == 0) return;   // sell_all: immer verkaufen
            if (*(int*)(s + 0x38F0) > 0 && *(int*)(s + 0x50C) < 500) return;                                                   // in Not: Spielregel
            bool waffe = w >= 17;
            long neu = max + *(int*)(a + 0xC4);
            if (*(int*)(s + 0x60) < *(int*)(a + 0x18)) { if (waffe) return; neu /= 4; }                                         // unbeliebt: Viertel bzw. Waffen alle
            else neu += *(int*)(s + 0x2A70 + w * 4);                                                                           // + Einkaufswunsch
            c.Reserve = (int)Math.Min(int.MaxValue, neu);
            Geaendert++;
        }
    }
}
