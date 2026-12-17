// o_ai_ally_goods – KI-Verbündete helfen einander mit Waren und Gold.
// Idee wie aic-tactics „Ally help/Goods and gold“ (nur Beschreibung gelesen); eigene Umsetzung nach daten\261209_RE_KI_Taktik_frei.md (2.3):
// DE lässt eine KI nur Menschen um Waren bitten (0x300F0) und gibt KIs untereinander nichts. Hier (C#, Simulationstakt, je KI einmal
// je [KiWaren] Abstand Takte): eine KI, die eine Ware auf ihrer Wunschliste hat (Spielerblock +0x2A70 + Ware·4) und sie nicht bezahlen
// kann (Preis 0xCEB10 > Gold), bekommt sie von einem ruhigen KI-Verbündeten desselben Teams, der genug davon hat (behält MindestBehalten,
// gibt höchstens AnteilProzent seines Bestands). Hopfen, Weizen, Bier nie; Nahrung nur, wenn der Bittsteller fast keine mehr hat.
// Gold: ist ein KI-Verbündeter bedroht (+0x3820) und hat weniger als GoldGrenze, gibt der reichste ruhige Verbündete Gold oberhalb
// GoldBehalten (höchstens GoldAnteilProzent davon). Übertragen über APIShared AllyTransfers (Vanilla-Senden 0xD7AD0, Prüfungen wie das Spiel).
using System;
using System.Runtime.InteropServices;
using APIShared.Economy;
using BepInEx.Configuration;
using SHCDESE.Interop;

namespace UcpDE
{
    internal static unsafe class KiWaren
    {
        internal static int Waren, Gold, Fehlgeschlagen;
        private const long PB = 0x379ADD0, KI = 0x8574C44, TEAM = 0x37EDF3C;
        private const int PBS = 0x583C, WUNSCH = 0x2A70, BESTAND = 0x4D0, GOLD = 0x50C, BEDROHT = 0x3820, NAHRUNG_TAGE = 0x209C;
        // Bretter 2, Stein 4, Eisen 6, Pech 7, Mehl 16, Brot/Käse/Fleisch/Äpfel 10–13, Bögen…Rüstung 17–24 (eGoods); Bögen, Armbrüste, Speere, Piken, Streitkolben, Schwerter, Lederrüstung, Rüstung
        private static readonly int[] Liste = { 2, 4, 6, 7, 16, 10, 11, 12, 13, 17, 18, 19, 20, 21, 22, 23, 24 };
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PreisFn(IntPtr markt, int p, int ware, int menge);
        private static PreisFn _preis;
        private static byte* _b;
        private static ConfigEntry<int> _abstand, _behalten, _anteil, _goldGrenze, _goldBehalten, _goldAnteil;
        private static ConfigEntry<bool> _log;
        private static readonly int[] _naechster = new int[9];
        private static bool _fehler;
        private static int _zeilen, _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            KiBurgring.Starten(basis);
            KiTaktik.Standard("AllyGoods", true, "o_ai_ally_goods: this AI trades goods and gold with allied AIs.");
            KiTaktik.Standard("AllyGoldKeep", -1, "o_ai_ally_goods: the giver keeps this much gold (-1 = [AiAllyGoods] GoldKeep).", -1, 100000);
            KiTaktik.Standard("AllyRecruitGoldBuffer", 300, "o_ai_ally_goods: a threatened AI is supported up to its recruiting gold threshold plus this much (-1 = [AiAllyGoods] GoldThreshold).", -1, 100000);
            KiTaktik.Standard("AllyGoldSharePercent", 25, "o_ai_ally_goods: this percent of the gold above AllyGoldKeep is added by the giver to a goods aid for a poorer ally (0 = nothing).", -1, 100);
            KiTaktik.Standard("AllyMonthlyGivePercent", 30, "o_ai_ally_goods: percent of each good the giver hands out per month (-1 = [AiAllyGoods] SharePercent per aid).", -1, 100);
            _preis = (PreisFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xCEB10), typeof(PreisFn));
            _abstand = cfg.Bind("AiAllyGoods", "Interval", 1200, "o_ai_ally_goods: this many simulation ticks between two aids to the same AI.");
            _behalten = cfg.Bind("AiAllyGoods", "MinKeep", 20, "o_ai_ally_goods: the giver always keeps this much of a good.");
            _anteil = cfg.Bind("AiAllyGoods", "SharePercent", 30, "o_ai_ally_goods: the giver gives at most this percent of its stock per aid.");
            _goldGrenze = cfg.Bind("AiAllyGoods", "GoldThreshold", 300, "o_ai_ally_goods: a threatened AI with less gold than this gets gold.");
            _goldBehalten = cfg.Bind("AiAllyGoods", "GoldKeep", 1000, "o_ai_ally_goods: the giver always keeps this much gold.");
            _goldAnteil = cfg.Bind("AiAllyGoods", "GoldSharePercent", 25, "o_ai_ally_goods: at most this percent of the gold above GoldKeep.");
            _log = cfg.Bind("AiAllyGoods", "Log", true, "o_ai_ally_goods: log every aid (max 200 lines).");
            SimTakt.Anmelden("kiwaren", Takt, "o_ai_ally_goods");
        }

        private static readonly int[,] _gegeben = new int[9, 32];   // je Geber und Ware in diesem Monat
        private static int _monat = -1;
        private static int Wert(int p, string feld, int sonst) { int v = KiTaktik.Zahl(p, feld); return v < 0 ? sonst : v; }
        private static int GoldSchwelle(int p)
        {
            int puffer = KiTaktik.Zahl(p, "AllyRecruitGoldBuffer"), c = *(int*)(P(p) + 0x2300);
            return puffer < 0 || c <= 0 ? _goldGrenze.Value : *(int*)(_b + 0x404C950 + (long)(c - 1) * 0x5E4 + 0xC8) + puffer;   // RecruitGoldThreshold + Puffer
        }

        private static byte* P(int p) => _b + PB + (long)p * PBS;
        private static bool IstKi(int p) => *(int*)(_b + KI + p * 4) > 0;
        private static int Team(int p) => *(int*)(_b + TEAM + p * 4);
        private static void L(string s) { if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo("[o_ai_ally_goods] " + s); }

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt) Array.Clear(_naechster, 0, 9);
                _letzterTakt = takt;
                KiTaktik.Takt(takt);
                if (takt / 800 != _monat) { _monat = takt / 800; Array.Clear(_gegeben, 0, _gegeben.Length); }
                if (takt % 40 != 31) return;
                for (int a = 1; a <= 8; a++)
                {
                    if (!IstKi(a) || Team(a) == 0 || takt < _naechster[a] || !KiTaktik.Schalter(a, "AllyGoods")) continue;
                    byte* pa = P(a);
                    bool geholfen = false;
                    // Waren
                    foreach (int w in Liste)
                    {
                        int wunsch = *(int*)(pa + WUNSCH + w * 4);
                        if (wunsch <= 0) continue;
                        if (w >= 10 && w <= 13 && *(int*)(pa + NAHRUNG_TAGE) >= 5) continue;
                        int gold = *(int*)(pa + GOLD);
                        if (_preis(new IntPtr(_b + 0x366C210), a, w, wunsch) <= gold) continue;   // kann selbst kaufen
                        int g = Geber(a, w, out int verfuegbar);
                        if (g == 0) continue;
                        int menge = Math.Min(wunsch, verfuegbar);
                        if (Senden(g, a, (eGoods)w, menge)) { *(int*)(pa + WUNSCH + w * 4) = Math.Max(0, wunsch - menge); Waren++; geholfen = true; Zugabe(g, a); L($"player {g} gives player {a} {menge} x good {w} (wish {wunsch}, gold {gold})"); break; }
                    }
                    // Gold
                    if (!geholfen && *(int*)(pa + BEDROHT) != 0 && *(int*)(pa + GOLD) < GoldSchwelle(a))
                    {
                        int best = 0, bestGold = 0;
                        for (int g = 1; g <= 8; g++)
                        {
                            if (g == a || !IstKi(g) || Team(g) != Team(a) || *(int*)(P(g) + BEDROHT) != 0) continue;
                            int gg = *(int*)(P(g) + GOLD);
                            gg -= Wert(g, "AllyGoldKeep", _goldBehalten.Value);   // Überschuss
                            if (gg > bestGold && KiTaktik.Schalter(g, "AllyGoods")) { best = g; bestGold = gg; }
                        }
                        if (best != 0)
                        {
                            int menge = Math.Min(bestGold, GoldSchwelle(a) - *(int*)(pa + GOLD));   // so viel, wie bis zur Schwelle fehlt
                            if (menge > 0 && Senden(best, a, (eGoods)15, menge)) { Gold++; geholfen = true; L($"player {best} gives player {a} {menge} gold"); }
                        }
                    }
                    if (geholfen) _naechster[a] = takt + _abstand.Value;
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_ai_ally_goods] " + ex); } }
        }

        // freiwillige Goldzugabe zu einer Warenhilfe, nur an einen ärmeren Verbündeten
        private static void Zugabe(int g, int a)
        {
            int ueber = *(int*)(P(g) + GOLD) - Wert(g, "AllyGoldKeep", _goldBehalten.Value), menge = ueber * Wert(g, "AllyGoldSharePercent", _goldAnteil.Value) / 100;
            if (menge <= 0 || *(int*)(P(a) + GOLD) >= *(int*)(P(g) + GOLD)) return;
            menge = Math.Min(menge, (*(int*)(P(g) + GOLD) - *(int*)(P(a) + GOLD)) / 2);
            if (menge > 0 && Senden(g, a, (eGoods)15, menge)) Gold++;
        }

        // ruhiger KI-Verbündeter mit dem größten verfügbaren Überschuss der Ware
        private static int Geber(int a, int w, out int verfuegbar)
        {
            int best = 0; verfuegbar = 0;
            for (int g = 1; g <= 8; g++)
            {
                if (g == a || !IstKi(g) || Team(g) != Team(a) || !KiTaktik.Schalter(g, "AllyGoods")) continue;
                byte* pg = P(g);
                if (*(int*)(pg + BEDROHT) != 0 || *(int*)(pg + WUNSCH + w * 4) > 0) continue;
                int bestand = *(int*)(pg + BESTAND + w * 4);
                int monat = KiTaktik.Zahl(g, "AllyMonthlyGivePercent");
                int frei = Math.Min(bestand - _behalten.Value, monat < 0 ? bestand * _anteil.Value / 100 : (bestand + _gegeben[g, w]) * monat / 100 - _gegeben[g, w]);
                if (frei > verfuegbar) { verfuegbar = frei; best = g; }
            }
            return best;
        }

        private static bool Senden(int g, int a, eGoods ware, int menge)
        {
            bool ok;
            try { ok = AllyTransfers.TryExecute(new AllyTransferRequest(g, a, ware, menge), out AllyTransferResult r, out string grund); if (!ok) L($"sending {menge} x {ware} from {g} to {a} rejected: {grund}"); }
            catch (Exception e) { ok = false; L("Senden: " + e.Message); }
            if (!ok) Fehlgeschlagen++; else if ((int)ware < 32 && g >= 1 && g <= 8) _gegeben[g, (int)ware] += menge;
            return ok;
        }
    }
}
