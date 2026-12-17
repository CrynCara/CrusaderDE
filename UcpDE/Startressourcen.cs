// o_start_resources – extra start goods for the local human player (idea: UCP3 startResources by gynt, MIT).
// The start-goods table of the game (RVA 0x2D4E40) and the gold table (0x2D4DA0) are overwritten by lobby/map data in DE, so the
// per-mode table options of the original were removed in 0.22.0. What works: booking goods through the game function 0xB58B0.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Startressourcen
    {
        internal static readonly Dictionary<string, int> Waren = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "holz", 2 }, { "hopfen", 3 }, { "stein", 4 }, { "eisen", 6 }, { "pech", 7 }, { "weizen", 9 }, { "brot", 10 },
            { "kaese", 11 }, { "fleisch", 12 }, { "obst", 13 }, { "bier", 14 }, { "mehl", 16 }, { "boegen", 17 },
            { "armbrueste", 18 }, { "speere", 19 }, { "piken", 20 }, { "streitkolben", 21 }, { "schwerter", 22 },
            { "lederruestungen", 23 }, { "metallruestungen", 24 },
            { "wood", 2 }, { "hops", 3 }, { "stone", 4 }, { "iron", 6 }, { "pitch", 7 }, { "wheat", 9 }, { "bread", 10 }, { "cheese", 11 },
            { "meat", 12 }, { "fruit", 13 }, { "ale", 14 }, { "flour", 16 }, { "bows", 17 }, { "crossbows", 18 }, { "spears", 19 }, { "pikes", 20 },
            { "maces", 21 }, { "swords", 22 }, { "leatherarmor", 23 }, { "metalarmor", 24 },
        };
        internal static void Anwenden(IntPtr basis, ConfigFile cfg)
        {
            byte* b = (byte*)basis;
            const string a = "StartResources";
            // 0.8.1: Die Tabelle wird in DE beim Start von Lobby-/Kartendaten überschrieben (Tests SW3–SW5); das Rohstofffeld
            // 0x379B2A0 wird aus den Lagern neu berechnet. Wirksamer Weg: Waren über die Spielfunktion 0xB58B0
            // AddGoods(Gebäudeverwaltung 0x64CCBB0, Spieler, Ware, Menge) einbuchen (prüft Lagerplatz; so kauft auch der Markt 0xD5A00 ein).
            _spieler = cfg.Bind(a, "ExtraGoods_Player", "", "o_start_resources: extra starting goods for the human (local) player, " +
                                "booked in 1 game second after mission start through the game function (like deliveries), e.g. \"wood=100,stone=50,bread=60\". Names: wood, hops, stone, iron, pitch, wheat, bread, cheese, meat, fruit, ale, flour, bows, crossbows, spears, pikes, maces, swords, leatherarmor, metalarmor. Empty = nothing.");
            _b = b;
            _add = (AddFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(basis.ToInt64() + 0xB58B0), typeof(AddFn));
            if (_spieler.Value.Trim().Length > 0) SimTakt.Anmelden("start-resources", Takt, "o_start_resources");
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long AddFn(IntPtr buildings, int player, int good, int amount);
        private const long BUILDINGS = 0x64CCBB0, LOCAL = 0x88E3D70;
        private static ConfigEntry<string> _spieler;
        internal static readonly Dictionary<string, int> Einheiten = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "bogen", 22 }, { "armbrust", 23 }, { "speer", 24 }, { "pike", 25 }, { "kolben", 26 }, { "schwert", 27 }, { "ritter", 28 },
            { "arabbogen", 70 }, { "sklave", 71 }, { "schleuder", 72 }, { "assassine", 73 }, { "pferdebogen", 74 }, { "arabschwert", 75 },
            { "feuerwerfer", 76 }, { "moench", 37 }, { "ingenieur", 30 }, { "leiter", 29 }, { "tunnel", 5 },
            { "archer", 22 }, { "crossbowman", 23 }, { "spearman", 24 }, { "pikeman", 25 }, { "maceman", 26 }, { "swordsman", 27 }, { "knight", 28 },
            { "arabarcher", 70 }, { "slave", 71 }, { "slinger", 72 }, { "assassin", 73 }, { "horsearcher", 74 }, { "arabswordsman", 75 },
            { "firethrower", 76 }, { "monk", 37 }, { "engineer", 30 }, { "ladderman", 29 }, { "tunneler", 5 },
        };
        private static AddFn _add;
        private static byte* _b;
        private static int _letzterTakt = int.MaxValue;
        private static bool _erledigt;
        internal static int Gesetzt;

        private static void Takt(int tick)
        {
            try
            {
                if (tick < _letzterTakt) _erledigt = false;   // neue Mission (Zähler beginnt neu)
                _letzterTakt = tick;
                if (_erledigt || tick < 40) return;
                _erledigt = true;
                if (tick > 400) return;   // Spielstand geladen o. Ä.: nichts nachbuchen
                int p = *(int*)(_b + LOCAL);
                if (p < 1 || p > 8) return;
                foreach (string teil in _spieler.Value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = teil.Split('=');
                    if (kv.Length != 2 || !Waren.TryGetValue(kv[0].Trim(), out int idx) || !int.TryParse(kv[1].Trim(), out int wert) || wert <= 0) continue;
                    long r = _add(new IntPtr(_b + BUILDINGS), p, idx, wert);
                    Gesetzt++;
                    Plugin.Log.LogInfo($"[o_start_resources] player {p} +{wert} {kv[0].Trim()} booked (tick {tick}, return {r})");
                }
            }
            catch (Exception e) { Plugin.Log.LogError("[o_start_resources] " + e); }
        }
    }
}
