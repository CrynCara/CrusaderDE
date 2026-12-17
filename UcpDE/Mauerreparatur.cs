// o_wall_repair_keep – Mauer über beschädigte Zinne/Treppe ziehen repariert sie, statt sie umzubauen.
// Idee wie UCP3 „Smarter Walls“ (Teile Treppenreparatur behält Höhe, Zinnenreparatur behält Zinne; Monsterfish_), eigene
// Umsetzung nach daten\261208_RE_Mauerreparatur_Aussenposten.md (Teil A): Mauer ziehen 0x6F230 setzt eine beschädigte
// Mauerkachel auf Grundhöhe zurück und baut neu – eine Zinne wird dabei zur Mauer, eine Treppe zum mauerhohen Block.
// Hook 0x6F450 (patches.json, Datenblock WALLFN): nur für beschädigte Kacheln mit Mauer-Mapper (0x19) ruft die Höhle
// Reparieren(Kachel, x, y, Zinne). Rückgabe 1 = als Zinne neu bauen (Zinnen-Zweig 0x6F4B7, kostenlos wie Vanilla),
// 2 | Höhe << 8 = Treppe mit dieser Höhe (weiter bei 0x6F53D: Kosten 1, Einheiten, Wegnetz wie Vanilla), 0 = Vanilla.
// Die alte Treppenhöhe: Höhe + Schaden (Nahkampf) oder + 0x14 (erster Fernkampftreffer); entschieden über das 16er-Raster
// der heilen Treppen-Nachbarn. Gilt für Spieler-Mauerzüge; KI-Mauern (0x6CB20) unverändert.
using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using BepInEx.Configuration;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;

namespace UcpDE
{
    internal static unsafe class Mauerreparatur
    {
        internal static int Zinnen, Treppen;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RepFn(int kachel, int x, int y, int zinne);
        private static byte* _b;
        private static RepFn _fn;
        private static ConfigEntry<bool> _zinne, _treppe, _niedrig, _loggen;
        private static int _mapper;                                             // Mapper des laufenden Mauerzugs (SE OnBuildWall)
        private static readonly List<int> _niedrigRepariert = new List<int>();
        private static bool _fehler;
        private static int _zeilen;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _zinne = cfg.Bind("Walls", "KeepCrenel", true, "Dragging a wall over a damaged crenel repairs the crenel (instead of turning it into a wall).");
            _treppe = cfg.Bind("Walls", "KeepStairs", true, "Dragging a wall over a damaged stairs restores the step height (instead of a wall-high block).");
            _niedrig = cfg.Bind("Walls", "KeepStairsLowWall", true, "A low wall (wooden wall) over damaged stairs also restores the step height.");
            // Niedrige Mauer: 0x6F716 gibt der Kachel danach den Merker „niedrig“ (0x10000), den eine Treppe nicht hat – nach dem Zug entfernen
            BuildingR3EventHooks.OnBuildWall.Observable.Subscribe(e =>
            {
                _mapper = e.Phase == EventHookPhase.Pre ? (int)e.WallType : 0;
                if (e.Phase != EventHookPhase.Pre) foreach (int t in _niedrigRepariert) *(int*)(_b + 0x48F71B0 + (long)t * 4) &= ~0x10000;
                _niedrigRepariert.Clear();
            });
            _loggen = cfg.Bind("Walls", "Log", false, "Write repairs to the log (max 200 lines).");
            _fn = Reparieren;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
            Plugin.Log.LogInfo("[o_wall_repair_keep] active.");
        }

        private static int Idx(int x, int y) => *(int*)(_b + 0x402FF2C + y * 12) + x;

        private static bool Passt(int c, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((dx == 0 && dy == 0) || (uint)(x + dx) >= 800 || (uint)(y + dy) >= 800 || _b[0x3A11EA4 + (y + dy) * 800 + x + dx] == 0) continue;
                    int t = Idx(x + dx, y + dy);
                    int fl = *(int*)(_b + 0x48F71B0 + (long)t * 4);
                    if ((fl & 0x900) != 0x900 || _b[0x5001730 + t] != 0) continue;
                    if (((c - _b[0x4DDD350 + t]) & 15) == 0) return true;
                }
            return false;
        }

        // auch vom Abnahmetest aufgerufen
        internal static int Reparieren(int kachel, int x, int y, int zinne)
        {
            try
            {
                if (kachel <= 0 || kachel >= 0x4E520) return 0;
                int fl = *(int*)(_b + 0x48F71B0 + (long)kachel * 4);
                if (zinne == 1)
                {
                    if (!_zinne.Value) return 0;
                    Zinnen++;
                    if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_wall_repair_keep] crenel {x},{y} repaired"); }
                    return 1;
                }
                if ((fl & 0x800) == 0 || !_treppe.Value) return 0;
                if (_mapper == 0x2E)
                {
                    if (!_niedrig.Value) return 0;
                    _niedrigRepariert.Add(kachel);
                }
                int h = _b[0x4DDD350 + kachel], g = _b[0x4E2B870 + kachel], d = _b[0x5001730 + kachel];
                int c1 = h + d, c2 = h + d + 0x14;
                int wahl = Passt(c1, x, y) ? c1 : Passt(c2, x, y) ? c2 : c1;
                wahl = Math.Max(g + 1, Math.Min(Math.Min(255, g + 0x5A), wahl));
                Treppen++;
                if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_wall_repair_keep] stairs {x},{y}: height {h} damage {d} -> {wahl}"); }
                return 2 | (wahl << 8);
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_wall_repair_keep] " + ex); }
                return 0;
            }
        }
    }
}
