// o_tannery_meat – Gerbereien liefern Fleisch für Jäger.
// Idee wie UCP3 „Smarter Buildings“ (Teil Fleisch aus Gerbereien; Monsterfish_), eigene Umsetzung nach
// daten\261208_RE_Gebaeude_Torhaus.md (A3): Legt ein Gerber Kuhhäute ab (SE OnTannerStoreCowHides, Post), entsteht an der Tür
// der Gerberei ein Kadaver – ein wilder Hirsch (Besitzer 0, Typ 44), der sofort getötet wird. Die Kadaversuche der Jäger
// (0x18B640: Besitzer 0, Typ 0x2C, stirbt) findet ihn, wenn kein lebendes Wild in der Nähe ist; der Jäger bringt Fleisch.
// Höchstens [Gerber] KadaverJeGerberei liegen gleichzeitig an einer Gerberei. Erzeugen/Töten im Simulationstakt
// (ein Takt Abstand, weil neue Einheiten erst im nächsten Takt in der Liste stehen).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using R3;
using SHCDESE.API;
using SHCDESE.Interop;

namespace UcpDE
{
    internal static unsafe class Gerberfleisch
    {
        internal static int Kadaver, Ereignisse;
        private struct Auftrag { public int Gerberei, X, Y, Takt; public HashSet<int> Vorher; }
        private static readonly Queue<(int Gerberei, int X, int Y)> _neu = new Queue<(int, int, int)>();
        private static readonly List<Auftrag> _toeten = new List<Auftrag>();
        private static readonly Dictionary<int, int> _kadaverGerberei = new Dictionary<int, int>();   // Hirsch-UID → Gerberei
        private static byte* _b;
        private static ConfigEntry<int> _max;
        private static ConfigEntry<bool> _loggen;
        private static bool _fehler;
        private static int _zeilen;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _max = cfg.Bind("Tannery", "CarcassesPerTannery", 2, "This many carcasses may lie at a tannery at the same time.");
            _loggen = cfg.Bind("Tannery", "Log", false, "Write created carcasses to the log (max 200 lines).");
            SHCDESE.EventAPI.UnitR3EventHooks.OnTannerStoreCowHides.Observable.Subscribe(Abgelegt);
            SimTakt.Anmelden("gerberfleisch", Takt, "o_tannery_meat");
            Plugin.Log.LogInfo("[o_tannery_meat] active.");
        }

        private static void Abgelegt(SHCDESE.EventAPI.Units.UnitTannerStoreCowHidesEventArgs a)
        {
            try
            {
                if (a.Phase != SHCDESE.EventAPI.EventHookPhase.Post) return;
                int nr = a.UnitId;
                if (nr <= 0 || nr >= 0x4000) return;
                byte* e = _b + 0x67E8400 + (long)nr * 0x490;
                int x = *(short*)(e + 0x71C), y = *(short*)(e + 0x71E);
                int kachel = *(int*)(e + 0x72C), geb = 0;
                if (kachel > 0 && kachel < 0x4E520) geb = *(short*)(_b + 0x4B6AA50 + (long)kachel * 2);
                if (geb > 0 && *(short*)(_b + 0x64CCBB0 + (long)geb * 0x32C + 0x12E) == 16)
                {
                    byte* g = _b + 0x64CCBB0 + (long)geb * 0x32C;
                    x = *(short*)(g + 0x15A); y = *(short*)(g + 0x15C);
                }
                Ereignisse++;
                lock (_neu) _neu.Enqueue((geb, x, y));
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tannery_meat] " + ex); }
            }
        }

        // auch vom Abnahmetest aufgerufen
        internal static void Melden(int gerberei, int x, int y) { lock (_neu) _neu.Enqueue((gerberei, x, y)); }

        private static HashSet<int> HirscheBei(int x, int y)
        {
            var r = new HashSet<int>();
            byte* ein = _b + 0x67E8400;
            int n = Math.Min(*(int*)ein, 0x4000);
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (*(short*)(e + 0x6E6) != 44 || *(short*)(e + 0x6E4) != 2) continue;
                if (Math.Abs(*(short*)(e + 0x71C) - x) <= 2 && Math.Abs(*(short*)(e + 0x71E) - y) <= 2) r.Add(i);
            }
            return r;
        }

        private static int LiegenAn(int gerberei)
        {
            int zahl = 0;
            var weg = new List<int>();
            byte* ein = _b + 0x67E8400;
            int n = Math.Min(*(int*)ein, 0x4000);
            var lebend = new HashSet<int>();
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (*(short*)(e + 0x6E6) == 44 && *(short*)(e + 0x6E4) == 2) lebend.Add(*(int*)(e + 0x6F0));
            }
            foreach (var kv in _kadaverGerberei)
            {
                if (!lebend.Contains(kv.Key)) weg.Add(kv.Key);
                else if (kv.Value == gerberei) zahl++;
            }
            foreach (int u in weg) _kadaverGerberei.Remove(u);
            return zahl;
        }

        private static void Takt(int takt)
        {
            try
            {
                // 1. im vorigen Takt erzeugte Hirsche töten
                for (int k = _toeten.Count - 1; k >= 0; k--)
                {
                    var a = _toeten[k];
                    if (takt - a.Takt < 1) continue;
                    _toeten.RemoveAt(k);
                    foreach (int i in HirscheBei(a.X, a.Y))
                    {
                        if (a.Vorher.Contains(i)) continue;
                        byte* e = _b + 0x67E8400 + (long)i * 0x490;
                        if (*(short*)(e + 0x6EE) != 0 || *(short*)(e + 0x8F8) != 0) continue;
                        _kadaverGerberei[*(int*)(e + 0x6F0)] = a.Gerberei;
                        GameUnitManagerAPI.Instance.KillUnit(i);
                        Kadaver++;
                        if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_tannery_meat] Carcass {i} at tannery {a.Gerberei} ({a.X},{a.Y})"); }
                        break;
                    }
                }
                // 2. neue Aufträge: Hirsch erzeugen
                while (true)
                {
                    (int Gerberei, int X, int Y) w;
                    lock (_neu) { if (_neu.Count == 0) break; w = _neu.Dequeue(); }
                    if (w.Gerberei > 0 && LiegenAn(w.Gerberei) >= Math.Max(0, _max.Value)) continue;
                    var vorher = HirscheBei(w.X, w.Y);
                    GameUnitManagerAPI.Instance.CreateUnitWorld(0, 0, w.X * 8 + 4, w.Y * 8 + 4, 0, eChimps.CHIMP_TYPE_DEER);
                    _toeten.Add(new Auftrag { Gerberei = w.Gerberei, X = w.X, Y = w.Y, Takt = takt, Vorher = vorher });
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tannery_meat] " + ex); }
            }
        }
    }
}
