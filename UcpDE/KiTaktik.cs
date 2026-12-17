// Taktik-Werte je KI-Gegner (eigener Nachbau der aic-tactics-Felder, nur nach deren Anleitung).
// Quelle 1: Block "aictactics" neben "lord" in der .lordjson (LocalLow\…\CustomLords\<KI>\ bzw. ExtendedLords\<KI>\), z. B.
//   "aictactics": { "PatrolMode": "Spread", "PatrolRadius": 14, "DefenceDistances": true, "SiegeScreen": "Native" }
//   Feldnamen wie bei aic-tactics, mit oder ohne Vorsatz "AICTactics_".
// Quelle 2 (fehlt das Feld): die Einstellung in xcara.ucpde.cfg, Abschnitt [KiTaktik].
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using SHCDESE.API;

namespace UcpDE
{
    internal static unsafe class KiTaktik
    {
        private static ConfigFile _cfg;
        private static string _pfad;
        private static Dictionary<string, Dictionary<string, string>> _bloecke = new Dictionary<string, Dictionary<string, string>>();
        private static readonly Dictionary<string, string>[] _jeSpieler = new Dictionary<string, string>[9];
        private static readonly Dictionary<string, ConfigEntryBase> _standard = new Dictionary<string, ConfigEntryBase>(StringComparer.OrdinalIgnoreCase);
        private static readonly Regex BlockRx = new Regex("\"aictactics\"\\s*:\\s*\\{", RegexOptions.IgnoreCase);
        private static readonly Regex PaarRx = new Regex("\"(?<k>[A-Za-z_0-9]+)\"\\s*:\\s*(\"(?<s>[^\"]*)\"|(?<z>-?[0-9]+|true|false))");
        private static readonly Regex ListeRx = new Regex("\"(?<k>[A-Za-z_]+)\"\\s*:\\s*\\[(?<l>[^\\[\\]{}]*)\\]");
        private static Dictionary<string, string> _test;
        private static readonly HashSet<int> _testSpieler = new HashSet<int>();
        private static int _letzter = int.MaxValue;
        internal static event Action Geaendert;   // nach jedem Wechsel der Werte (Missionsstart, neue Namen)
        internal static Dictionary<string, string> Block(int p) => p >= 1 && p <= 8 ? _jeSpieler[p] : null;   // Werte der KI aus ihrer lordjson, sonst null

        // in Awake (Hauptthread): persistentDataPath ist nur dort lesbar
        internal static void Vorbereiten(ConfigFile cfg)
        {
            if (_cfg != null) return;
            _cfg = cfg;
            string t = cfg.Bind("AiTactics", "TestBlock", "", "For tests only: content of an \"aictactics\" block (without the outer braces) for all AIs without their own block.").Value;
            if (!string.IsNullOrWhiteSpace(t)) _test = Werte(t);
            foreach (string n in cfg.Bind("AiTactics", "TestPlayers", "", "For tests only: TestBlock applies to these player slots (e.g. 1,3), also instead of their own block. Empty = all AIs without their own block.").Value.Split(','))
                if (int.TryParse(n.Trim(), out int nr)) _testSpieler.Add(nr);
            try { _pfad = UnityEngine.Application.persistentDataPath; } catch (Exception e) { Plugin.Log.LogWarning("[AiTactics] " + e.Message); }
        }

        internal static void Standard(string feld, int wert, string text, int min, int max) =>
            _standard[feld] = _cfg.Bind("AiTactics", feld, wert, new ConfigDescription(text, new AcceptableValueRange<int>(min, max)));
        internal static void Standard(string feld, bool wert, string text) => _standard[feld] = _cfg.Bind("AiTactics", feld, wert, text);
        internal static void Standard(string feld, string wert, string text, params string[] erlaubt) =>
            _standard[feld] = erlaubt.Length == 0 ? _cfg.Bind("AiTactics", feld, wert, text) : _cfg.Bind("AiTactics", feld, wert, new ConfigDescription(text, new AcceptableValueList<string>(erlaubt)));

        internal static string Text(int p, string feld) =>
            p >= 1 && p <= 8 && _jeSpieler[p] != null && _jeSpieler[p].TryGetValue(feld, out string w) ? w : Convert.ToString(_standard[feld].BoxedValue);
        internal static int Zahl(int p, string feld) => int.TryParse(Text(p, feld), out int n) ? n : Convert.ToInt32(_standard[feld].BoxedValue);
        internal static bool Schalter(int p, string feld) => bool.TryParse(Text(p, feld), out bool b) ? b : Convert.ToBoolean(_standard[feld].BoxedValue);

        // je Simulationstakt; liest bei neuer Mission alle .lordjson und danach alle 1000 Takte die Namen neu (mehrfacher Aufruf schadet nicht)
        internal static void Takt(int takt)
        {
            if (takt == _letzter) return;
            bool neu = takt < _letzter;
            _letzter = takt;
            if (neu) _bloecke = Lesen();
            if (!neu && takt % 1000 != 0 && (takt > 200 || takt % 40 != 0)) return;
            bool anders = neu;
            for (int p = 1; p <= 8; p++)
            {
                string name = null;
                try { name = GameAIManagerAPI.Instance.GetCustomAILordNameByPlayerId(p); } catch { }
                Dictionary<string, string> w = null;
                if (!string.IsNullOrEmpty(name)) _bloecke.TryGetValue(name, out w);
                if (_test != null && (_testSpieler.Count > 0 ? _testSpieler.Contains(p) : w == null) && KiBurgring.B_gesetzt && KiBurgring.IstKi(p)) w = _test;
                if (w != null && !ReferenceEquals(w, _jeSpieler[p]))
                    Plugin.Log.LogInfo($"[AiTactics] player {p} ({name}): {string.Join(", ", w.Where(kv => kv.Key != "__roh").Select(kv => kv.Key + "=" + kv.Value))}");
                if (!ReferenceEquals(w, _jeSpieler[p])) anders = true;
                if (w != null && !ReferenceEquals(w, _jeSpieler[p])) Pruefen(p, name, w);
                _jeSpieler[p] = w;
            }
            if (anders) try { Geaendert?.Invoke(); } catch (Exception e) { Plugin.Log.LogError("[AiTactics] " + e); }
        }

        // Felder, die nur im Block vorkommen (ohne Vorgabe in der cfg); alles andere muss angemeldet sein
        internal static readonly HashSet<string> Bekannt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "__roh", "RecruitPolicy", "RecruitConditions", "When", "Strength", "HomeUnderThreat", "AttackActive", "DefenseIncomplete", "EquipmentSurplus", "Defense", "Raid", "Attack", "Sortie",
            "DefRecruitComposition", "RecruitInitialDefenseMonths", "RaidTargetPolicy", "RaidFocus", "Food", "Industry", "HighValue", "RaidRiskTolerance", "RaidGroupCount", "RaidMinGroupSize",
            "BuildingParts", "Provocation", "ProvocationRules", "MaxHops", "MaxIron", "MaxPitch", "MaxBows", "MaxCrossbows", "MaxSpears", "MaxPikes", "MaxMaces", "MaxSwords", "MaxLeatherArmor", "MaxMetalArmor"
        };
        private static void Pruefen(int p, string name, Dictionary<string, string> w)
        {
            foreach (var kv in w)
            {
                if (_standard.TryGetValue(kv.Key, out var e))
                {
                    var liste = e.Description?.AcceptableValues as AcceptableValueList<string>;
                    bool gut = liste != null ? liste.AcceptableValues.Contains(kv.Value, StringComparer.OrdinalIgnoreCase) : e.SettingType == typeof(int) ? int.TryParse(kv.Value, out _) : e.SettingType != typeof(bool) || bool.TryParse(kv.Value, out _);
                    if (!gut) Plugin.Log.LogWarning($"[AiTactics] player {p} ({name}): {kv.Key} = \"{kv.Value}\" is not a valid value.");
                }
                else if (!Bekannt.Contains(kv.Key) && !kv.Key.StartsWith("RecruitProb", StringComparison.OrdinalIgnoreCase))
                    Plugin.Log.LogWarning($"[AiTactics] player {p} ({name}): field \"{kv.Key}\" is unknown or its switch is off.");
            }
        }

        private static Dictionary<string, string> Werte(string block)
        {
            var w = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match x in PaarRx.Matches(block))
            {
                string k = x.Groups["k"].Value;
                if (k.StartsWith("AICTactics_", StringComparison.OrdinalIgnoreCase)) k = k.Substring(11);
                if (k.Equals("Choice", StringComparison.OrdinalIgnoreCase)) k = "AttackTargetPolicy";   // "AttackTargetPolicy": { "Choice": … }
                w[k] = x.Groups["s"].Success ? x.Groups["s"].Value : x.Groups["z"].Value;
            }
            foreach (Match x in ListeRx.Matches(block))   // reine Textlisten: ["A", "B"] → "A,B"
            {
                string k = x.Groups["k"].Value;
                if (k.StartsWith("AICTactics_", StringComparison.OrdinalIgnoreCase)) k = k.Substring(11);
                w[k] = x.Groups["l"].Value.Replace("\"", "").Replace(" ", "").Trim();
            }
            w["__roh"] = block;   // für verschachtelte Felder (RecruitConditions)
            return w;
        }

        // Inhalt des Blocks "aictactics": { … } einschließlich verschachtelter Klammern
        private static string BlockText(string json)
        {
            var m = BlockRx.Match(json);
            if (!m.Success) return null;
            int ab = m.Index + m.Length, tiefe = 1;
            for (int i = ab; i < json.Length; i++)
            {
                if (json[i] == '{') tiefe++;
                else if (json[i] == '}' && --tiefe == 0) return json.Substring(ab, i - ab);
            }
            return null;
        }

        // nur für die Abnahme (per Reflexion): Testwerte zur Laufzeit setzen; spieler wie TestSpieler ("1,3"), block leer = aus
        internal static void TestSetzen(string block, string spieler)
        {
            _test = string.IsNullOrWhiteSpace(block) ? null : Werte(block);
            _testSpieler.Clear();
            foreach (string n in (spieler ?? "").Split(','))
                if (int.TryParse(n.Trim(), out int nr)) _testSpieler.Add(nr);
            _letzter = int.MaxValue;
        }

        private static Dictionary<string, Dictionary<string, string>> Lesen()
        {
            var alle = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string ober in new[] { "CustomLords", "ExtendedLords" })
            {
                string wurzel = _pfad == null ? null : Path.Combine(_pfad, ober);
                if (wurzel == null || !Directory.Exists(wurzel)) continue;
                foreach (string ordner in Directory.GetDirectories(wurzel))
                    foreach (string datei in Directory.GetFiles(ordner, "*.lordjson"))
                        try
                        {
                            string block = BlockText(File.ReadAllText(datei));
                            if (block == null) continue;
                            var w = Werte(block);
                            alle[Path.GetFileName(ordner)] = w;
                            alle[Path.GetFileNameWithoutExtension(datei)] = w;
                            string info = Path.Combine(ordner, "info.json");
                            if (File.Exists(info))
                            {
                                var n = Regex.Match(File.ReadAllText(info), "\"Name\"\\s*:\\s*\"(?<n>[^\"]+)\"");
                                if (n.Success) alle[n.Groups["n"].Value] = w;
                            }
                        }
                        catch (Exception e) { Plugin.Log.LogWarning($"[AiTactics] {Path.GetFileName(datei)}: {e.GetType().Name}"); }
            }
            return alle;
        }
    }
}
