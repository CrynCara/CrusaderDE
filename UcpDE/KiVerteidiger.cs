// Burgverteidiger der KI (Funktion ai_defender_behaviour): Startrolle und Bewegung je Truppentyp, je KI überschreibbar.
// Eigener Nachbau des Verhaltensteils von aiv-troops-behaviour; nur dessen Beschreibung gelesen.
//
// Startrolle: 0x29520 teilt alle 50 Takte angekommene KI-Soldaten ohne Rolle ein: Grabentrupp 0x29360 (Rolle 5), wenn die KI Grabenarbeiter
//   hat (AIC+0x160 ≠ 0), der Typ graben kann (+0x9C6) und kein (Armbrust-)Bogenschütze ist, sonst Burgverteidiger 0x291F0 (Rolle 1).
//   Die Hooks auf beiden Aufrufen (0x29601, 0x2960D) wählen nach der Tabelle VROLLE. Ingenieure sammelt das Spiel hier nie ein.
// Bewegung: alle 200 Takte (0x2FE20) schickt das Spiel jede Gruppe der Verteidiger an einen AIV-Platz ihres Typs (0x3E850, Platz = r9d).
//   0x3D9E0 und 0x3DEE0: Gruppe i steht fest auf Platz i. 0x3DB30 (Speer, Streitkolben, berittene Bogenschützen, Kamelreiter 78, 84, 85):
//   Platz = (Zähler PB+0x2B54 + i·Abstand) mod Plätze, sie streifen also. Die Hooks setzen r9d nach der Tabelle VBEWEG um.
// Werte: lordjson-Block "aictactics": "InitialRole_<Typ>": "defend"/"dig"/"native", "Movement_<Typ>": "hold"/"patrol"/"native";
//   fehlt das Feld: [Burgverteidiger] Startrolle / Bewegung, z. B. "Spearman=hold, Archer=patrol".
// Tabellen: VROLLE → Byte [Spieler·128 + Einheitentyp] (1 verteidigen, 2 graben); VBEWEG → Byte [Spieler·32 + Typnummer] (1 halten, 2 streifen).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class KiVerteidiger
    {
        // Name → Einheitentyp, Typnummer der Burgplätze (Tabelle 0x2CEE00)
        private static readonly Dictionary<string, (int Typ, int Nr)> Typen = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase)
        {
            { "Archer", (22, 6) }, { "Crossbowman", (23, 7) }, { "Spearman", (24, 8) }, { "Pikeman", (25, 9) }, { "Maceman", (26, 10) }, { "Swordsman", (27, 11) }, { "Knight", (28, 12) },
            { "Slave", (71, 13) }, { "Slinger", (72, 14) }, { "Assassin", (73, 15) }, { "ArabianArcher", (70, 16) }, { "HorseArcher", (74, 17) }, { "ArabianSwordsman", (75, 18) }, { "FireThrower", (76, 19) },
            { "CamelLancer", (78, 22) }, { "Healer", (79, 23) }, { "Eunuch", (80, 24) }, { "Ambusher", (81, 25) }, { "Skirmisher", (82, 26) }, { "HeavyCamel", (83, 27) }, { "Sapper", (84, 28) }, { "Demolisher", (85, 29) }
        };
        private const long GrabTabelle = 0x32B230;   // kann der Typ graben? (wird beim Anlegen nach Einheit +0x9C6 kopiert)

        private static byte* _modul, _rolle, _bewegung;
        private static ConfigEntry<string> _stdRolle, _stdBewegung;
        private static bool _fehler, _neu = true;
        private static readonly HashSet<string> _gemeldet = new HashSet<string>();
        private static readonly string[] _stand = new string[9];

        internal static void Starten(IntPtr basis, long rolleAdr, long bewegAdr, ConfigFile cfg)
        {
            _modul = (byte*)basis;
            KiBurgring.Starten(basis);
            _stdRolle = cfg.Bind("CastleDefenders", "InitialRole", "", "Initial role of all AIs without their own value, e.g. \"Pikeman=dig, Spearman=defend\" (native, defend, dig). Empty = as in the game. Types: " + string.Join(", ", Typen.Keys));
            _stdBewegung = cfg.Bind("CastleDefenders", "Movement", "", "Movement of the castle defenders of all AIs without their own value, e.g. \"Spearman=hold, Archer=patrol\" (native, hold, patrol). Empty = as in the game.");
            foreach (string n in Typen.Keys) { KiTaktik.Bekannt.Add("InitialRole_" + n); KiTaktik.Bekannt.Add("Movement_" + n); }
            _rolle = Leer(9 * 128); _bewegung = Leer(9 * 32);
            *(long*)rolleAdr = (long)_rolle;
            *(long*)bewegAdr = (long)_bewegung;
            _stdRolle.SettingChanged += (a, b) => _neu = true;
            _stdBewegung.SettingChanged += (a, b) => _neu = true;
            KiTaktik.Geaendert += () => _neu = true;
            SimTakt.Anmelden("kiverteidiger", Takt, "ai_defender_behaviour");
        }

        private static byte* Leer(int n)
        {
            byte* z = (byte*)Marshal.AllocHGlobal(n);
            for (int i = 0; i < n; i++) z[i] = 0;
            return z;
        }

        private static void Takt(int takt)
        {
            try
            {
                KiTaktik.Takt(takt);
                if (!_neu && takt % 200 != 0) return;
                _neu = false;
                var sr = Liste(_stdRolle.Value); var sb = Liste(_stdBewegung.Value);
                for (int p = 1; p <= 8; p++)
                {
                    bool ki = KiBurgring.IstKi(p);
                    var block = ki ? KiTaktik.Block(p) : null;
                    string log = "";
                    foreach (var t in Typen)
                    {
                        int r = !ki ? 0 : Wert(block, "InitialRole_" + t.Key, sr, t.Key, "defend", "dig");
                        int b = !ki ? 0 : Wert(block, "Movement_" + t.Key, sb, t.Key, "hold", "patrol");
                        if (r == 2 && *(short*)(_modul + GrabTabelle + t.Value.Typ * 4) == 0)
                        {
                            r = 0;
                            if (_gemeldet.Add("grab" + t.Key)) Plugin.Log.LogWarning($"[ai_defender_behaviour] {t.Key} cannot dig - InitialRole_{t.Key} stays as in the game.");
                        }
                        _rolle[p * 128 + t.Value.Typ] = (byte)r;
                        _bewegung[p * 32 + t.Value.Nr] = (byte)b;
                        if (r != 0) log += $" {t.Key}:{(r == 1 ? "defend" : "dig")}";
                        if (b != 0) log += $" {t.Key}:{(b == 1 ? "hold" : "patrol")}";
                    }
                    if (log != "" && log != _stand[p]) Plugin.Log.LogInfo($"[ai_defender_behaviour] player {p}:{log}");
                    _stand[p] = log;
                }
            }
            catch (Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_defender_behaviour] " + e); } }
        }

        // 0 = wie im Spiel, 1 = eins, 2 = zwei
        private static int Wert(Dictionary<string, string> block, string feld, Dictionary<string, string> standard, string typ, string eins, string zwei)
        {
            if (!(block != null && block.TryGetValue(feld, out string w)) && !standard.TryGetValue(typ, out w)) return 0;
            if (w.Equals(eins, StringComparison.OrdinalIgnoreCase)) return 1;
            if (w.Equals(zwei, StringComparison.OrdinalIgnoreCase)) return 2;
            if (!w.Equals("native", StringComparison.OrdinalIgnoreCase) && _gemeldet.Add(feld + w)) Plugin.Log.LogWarning($"[ai_defender_behaviour] {feld} = \"{w}\" is not a valid value (native, {eins}, {zwei}).");
            return 0;
        }

        private static Dictionary<string, string> Liste(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string teil in (text ?? "").Split(','))
            {
                var kv = teil.Split('=');
                if (kv.Length != 2) continue;
                string k = kv[0].Trim();
                if (Typen.ContainsKey(k)) d[k] = kv[1].Trim();
                else if (_gemeldet.Add("typ" + k)) Plugin.Log.LogWarning($"[ai_defender_behaviour] [CastleDefenders]: troop type \"{k}\" is unknown.");
            }
            return d;
        }
    }
}
