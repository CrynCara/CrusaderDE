// Rennende Einheiten (Funktion ai_running_units): Streitkolbenträger, Speerträger, Schleuderer und Sklaven rennen, je KI schaltbar.
// Eigener Nachbau von running-units; nur dessen Beschreibung gelesen.
//
// Im Spiel: Einheit +0x916 ist der Lauf-Wert (−1 = hält an, 0 = geht, 1 = rennt). Der Verhaltenscode des Typs setzt ihn, der Bewegungstakt
// (0x1841E6 ff.) liest ihn: alle (Tempo +0x9A2 + Lauf-Wert + Gelände +0x74C + 1) Takte ein Schritt aus (Lauf-Wert + 1) Teilschritten.
// Bild +0x660: 1 = gehen, 0x81 = rennen. Der Hook sitzt auf dem Lesen des Werts (0x184203), also HINTER der Stelle, die der Tweaker belegt
// (0x1841E6, 6 Byte): beide vertragen sich, für die hier eingestellten KI-Typen gilt unsere Einstellung.
// Gerannt wird nur beim normalen Gehen (Bild 1 oder 0x81), nicht bei +0x8E6 oder +0x914 (dann geht auch die Vanilla-Laufabfrage im Schritt).
// Werte: lordjson-Block "aictactics": RunningUnits_Macemen / _Spearmen / _Slingers / _Slaves: 1 = rennen, 0 = wie im Spiel;
// 2 = wie im Spiel, nur beim Speerträger 2 = immer gehen. Fehlt das Feld: [RennendeEinheiten].
// Sklaven haben keine Lauf-Bilder (sie werden nur schneller).
// Tabelle LAUF → Byte [Spieler·128 + Einheitentyp]: 0 = wie im Spiel, 1 = rennen, 2 = gehen, 3 = rennen ohne Lauf-Bild.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class KiRennen
    {
        private static readonly (string Name, int Typ)[] Typen = { ("Macemen", 26), ("Spearmen", 24), ("Slingers", 72), ("Slaves", 71) };
        private static byte* _tabelle;
        private static ConfigEntry<string> _ki;
        private static bool _fehler, _neu = true;
        private static readonly string[] _stand = new string[9];

        internal static void Starten(IntPtr basis, long zeigerAdr, ConfigFile cfg)
        {
            KiBurgring.Starten(basis);
            _ki = cfg.Bind("RunningUnits", "AiDefault", "", "These units run for all AIs without their own value (Macemen, Spearmen, Slingers, Slaves; comma list). Empty = as in the game.");
            foreach (var t in Typen) KiTaktik.Bekannt.Add("RunningUnits_" + t.Name);
            _tabelle = (byte*)Marshal.AllocHGlobal(9 * 128);
            for (int i = 0; i < 9 * 128; i++) _tabelle[i] = 0;
            *(long*)zeigerAdr = (long)_tabelle;
            _ki.SettingChanged += (a, b) => _neu = true;
            KiTaktik.Geaendert += () => _neu = true;
            SimTakt.Anmelden("kirennen", Takt, "ai_running_units");
        }

        private static bool Enthaelt(string liste, string name)
        {
            foreach (string t in (liste ?? "").Split(',')) if (t.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void Takt(int takt)
        {
            try
            {
                KiTaktik.Takt(takt);
                if (!_neu && takt % 200 != 0) return;
                _neu = false;
                for (int p = 1; p <= 8; p++)
                {
                    bool ki = KiBurgring.IstKi(p);
                    var block = ki ? KiTaktik.Block(p) : null;
                    string log = "";
                    foreach (var t in Typen)
                    {
                        int n = ki && Enthaelt(_ki.Value, t.Name) ? 1 : 0;
                        if (block != null && block.TryGetValue("RunningUnits_" + t.Name, out string w) && int.TryParse(w, out int z)) n = z == 1 ? 1 : z == 2 && t.Typ == 24 ? 2 : 0;
                        _tabelle[p * 128 + t.Typ] = (byte)(n == 1 && t.Typ == 71 ? 3 : n);
                        if (n != 0) log += " " + t.Name + (n == 1 ? "" : " (walk)");
                    }
                    if (log != "" && log != _stand[p]) Plugin.Log.LogInfo($"[ai_running_units] player {p} runs:{log}");
                    _stand[p] = log;
                }
            }
            catch (Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_running_units] " + e); } }
        }
    }
}
