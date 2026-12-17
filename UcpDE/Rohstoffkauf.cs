// UcpDE 0.9.0 – „improved resource purchase“ (Funktion ai_improved_resource_purchase, eigene Regel vom 07.12.2026).
//
// Die KI kauft Werkstatt-Rohstoffe nach der Zahl ihrer verbrauchenden Betriebe:
//   N = Zahl der stehenden Betriebe (Zustand +0x12C == 2) dieser KI, die die Ware verbrauchen.
//   Lager < KaufenUnter·N  →  Wunschmenge = round(AuffuellenAuf·N) − Lager.
//   Holz  : Bogner (12) + Drechsler (14)          Eisen: Schmied (13) + Rüstungsschmied (15)
//   Mehl  : Bäcker (17); steht eine Mühle, mit MehlFaktorMitMuehle (0,5)
//   Weizen: Mühle (34) × MuehleZaehlt (3), mit WeizenHopfenFaktor (1,5)
//   Hopfen: Brauerei (18), mit WeizenHopfenFaktor (1,5)
//   Bier  : Gasthaus (22), nur wenn keine Brauerei steht
// Nur wenn die KI mindestens MindestGold hat. Gekauft wird auf dem normalen Weg der KI: Die Wunschmenge kommt in die
// Tabelle Spielerblock 0x366C210 + p·0x583C + 0x131630 + Ware·4, die Kaufschleife 0x3EC90 kauft sie über buyGoods 0x29650
// (Preis, Lagerplatz, Markt nötig; ohne Gold Bitte an Verbündete 0x300F0). Eine größere Wunschmenge aus anderem Anlass
// (Bau 0xCC420, Aushebung 0x40740) wird nie verkleinert.
// Ersetzt die alten Regeln (patches.json): Werkstatt-Nachkauf am Ende von 0x2AA20 (Holz 5/Eisen 2/Mehl 2/Hopfen 2 nach
// langer Leere) und Weizen-/Hopfen-Minimum in 0x2A420 (buy_wheat_at/buy_hops_at). Äpfel/Käse/Brot-Minimum bleibt.
// 0.21.4: gilt auch für die Zwischenwaren der xCara-Mods (Wachs, Rohhaut und alle künftigen): xCara Core führt die Liste und den Einkauf
// (xCara.Core.AiPurchases), dieses Modul setzt dort nur seine Mengenregel ein (QuantityRule, per Reflexion – Core ist nicht nötig).
// Läuft im APIShared-Simulationstakt.
using System;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Rohstoffkauf
    {
        private const long BUILDINGS = 0x64CCBB0, RES = 0x379B2A0, PLAYERS = 0x366C210, WISH = 0x131630, AILINEUP = 0x8574C44;
        private const int BS = 0x32C, PS = 0x583C;
        private const int B_STATE = 0x12C, B_TYPE = 0x12E, B_OWNER = 0x132;
        private const int WOOD = 2, HOPS = 3, IRON = 6, WHEAT = 9, ALE = 14, GOLD = 15, FLOUR = 16;
        private const int T_FLETCHER = 12, T_BLACKSMITH = 13, T_POLETURNER = 14, T_ARMORER = 15, T_BAKERY = 17, T_BREWERY = 18, T_INN = 22, T_MILL = 34;

        private static byte* _b;
        private static ConfigEntry<int> _minGold, _intervall, _muehle;
        private static ConfigEntry<float> _unter, _auf, _mehl, _weizenHopfen;
        private static ConfigEntry<bool> _bier, _log;
        private static readonly int[] _naechster = new int[9];
        private static int _logs;
        internal static int Gesetzt, Geprueft;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            const string a = "BetterPurchase";
            _minGold = cfg.Bind(a, "MinGold", 200, "ai_improved_resource_purchase: only if the AI has at least this much gold.");
            _unter = cfg.Bind(a, "BuyBelow", 0.5f, "Buy more when the stock is below this value × number of consuming workshops.");
            _auf = cfg.Bind(a, "FillUpTo", 0.8f, "Refill to this value × number of consuming workshops (rounded).");
            _mehl = cfg.Bind(a, "FlourFactorWithMill", 0.5f, "Flour: factor on both values if the AI has at least one mill.");
            _weizenHopfen = cfg.Bind(a, "WheatHopsFactor", 1.5f, "Wheat and hops: factor on both values.");
            _muehle = cfg.Bind(a, "MillCountsAs", 3, "For wheat, one mill counts as this many workshops (3 millers).");
            _bier = cfg.Bind(a, "AleWithoutBrewery", true, "Buy beer for inns, but only if the AI has no brewery.");
            _intervall = cfg.Bind(a, "IntervalSeconds", 2, "Interval between checks per AI (game seconds).");
            _log = cfg.Bind(a, "Log", true, "Write every target amount that was set to the log (max 300 lines).");
            SimTakt.Anmelden("ai-resource-purchase", Takt, "ai_improved_resource_purchase");
        }

        private static int* Lager(int p, int good) => (int*)(_b + RES + (long)p * PS + good * 4);
        private static int* Wunsch(int p, int good) => (int*)(_b + PLAYERS + WISH + (long)p * PS + good * 4);

        // Regel für alle bei xCara Core angemeldeten Waren: Faktor 1 auf beide Werte.
        internal static int Regelaufrufe, RegelMengen;
        private static bool _regelGesetzt;
        private static int RegelMenge(int p, string ware, int betriebe, int lager)
        {
            Regelaufrufe++;
            if (p < 1 || p > 8 || betriebe <= 0 || *Lager(p, GOLD) < _minGold.Value || lager >= _unter.Value * betriebe) return 0;
            int menge = Math.Max(0, (int)Math.Round(_auf.Value * betriebe, MidpointRounding.AwayFromZero) - lager);
            if (menge > 0) RegelMengen++;
            return menge;
        }

        private static void RegelEinsetzen()
        {
            if (_regelGesetzt) return;
            _regelGesetzt = true;   // beim ersten Takt sind alle Plugins geladen
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name != "xCara_Core") continue;
                var f = a.GetType("xCara.Core.AiPurchases")?.GetField("QuantityRule");
                if (f == null) { Plugin.Log.LogInfo("[ai_improved_resource_purchase] xCara Core without AiPurchases: rule only applies to the goods of the game."); return; }
                f.SetValue(null, (Func<int, string, int, int, int>)RegelMenge);
                Plugin.Log.LogInfo("[ai_improved_resource_purchase] rule also applies to the intermediate goods of the xCara mods (xCara Core AiPurchases).");
                return;
            }
        }

        private static void Takt(int tick)
        {
            try
            {
                if (tick < 0) return;
                RegelEinsetzen();
                int[,] n = null;
                for (int p = 1; p <= 8; p++)
                {
                    if (*(int*)(_b + AILINEUP + p * 4) <= 0) continue;
                    if (_naechster[p] == 0 || _naechster[p] > tick + 4000) _naechster[p] = tick + p * 7;   // gestaffelt; neue Mission
                    if (tick < _naechster[p]) continue;
                    _naechster[p] = tick + Math.Max(1, _intervall.Value) * 40;
                    Geprueft++;
                    if (*Lager(p, GOLD) < _minGold.Value) continue;
                    if (n == null) n = Zaehlen();
                    int brauerei = n[p, T_BREWERY], muehle = n[p, T_MILL];
                    Pruefen(p, WOOD, n[p, T_FLETCHER] + n[p, T_POLETURNER], 1f);
                    Pruefen(p, IRON, n[p, T_BLACKSMITH] + n[p, T_ARMORER], 1f);
                    Pruefen(p, FLOUR, n[p, T_BAKERY], muehle > 0 ? _mehl.Value : 1f);
                    Pruefen(p, WHEAT, muehle * Math.Max(1, _muehle.Value), _weizenHopfen.Value);
                    Pruefen(p, HOPS, brauerei, _weizenHopfen.Value);
                    if (_bier.Value && brauerei == 0) Pruefen(p, ALE, n[p, T_INN], 1f);
                }
            }
            catch (Exception e) { if (_logs++ < 5) Plugin.Log.LogError("[ai_improved_resource_purchase] " + e); }
        }

        // Betriebe je Spieler und Typ (nur stehende Gebäude)
        private static int[,] Zaehlen()
        {
            var n = new int[9, 40];
            byte* basis = _b + BUILDINGS;
            int anz = *(int*)(basis + 0x50);
            if (anz > 20000) anz = 20000;
            for (int i = 1; i < anz; i++)
            {
                byte* g = basis + (long)i * BS;
                if (*(short*)(g + B_STATE) != 2) continue;
                int o = *(short*)(g + B_OWNER), t = *(short*)(g + B_TYPE);
                if (o < 1 || o > 8 || t < 0 || t >= 40) continue;
                n[o, t]++;
            }
            return n;
        }

        private static void Pruefen(int p, int good, int betriebe, float faktor)
        {
            if (betriebe <= 0) return;
            double unter = _unter.Value * faktor * betriebe;
            int ziel = (int)Math.Round(_auf.Value * faktor * betriebe, MidpointRounding.AwayFromZero);
            int lager = *Lager(p, good);
            if (lager >= unter) return;
            int menge = ziel - lager;
            if (menge <= 0) return;
            int* w = Wunsch(p, good);
            if (*w >= menge) return;
            *w = menge;
            Gesetzt++;
            if (_log.Value && _logs < 300)
            {
                _logs++;
                Plugin.Log.LogInfo($"[ai_improved_resource_purchase] player {p}: good {good} stock {lager} < {unter:0.##} ({betriebe} workshops) → buying {menge} (target {ziel}), gold {*Lager(p, GOLD)}");
            }
        }
    }
}
