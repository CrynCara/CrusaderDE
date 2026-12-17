// o_breach_no_build – eine frische Tunnel-Bresche bleibt eine Weile offen.
// Idee wie UCP3 „Improved Tunnelers“ (Teil Bresche, Monsterfish_), eigene Umsetzung nach daten\261208_RE_Tunnel2.md (Punkt 2):
// Der Tunnelgräber (Typ 5) stürzt im Befehlszustand +0x918 = 4 ein und ist danach tot. C# merkt sich im Simulationstakt je
// Tunnelgräber in Zustand 4 seine Kachel; verschwindet er, entsteht dort eine Bresche für [Tunnel] BrescheSperrSekunden.
// Der Bauplatzprüfer 0x77E60 meldet über das SE-Ereignis OnPlacementValidation jede Platzierung (Spieler, KI, intern);
// liegt der Bauplatz in [Tunnel] BrescheRadius um eine aktive Bresche, wird er gesperrt (CustomValidationRules +
// ForceBlockPlacementState). Ausgenommen: Ruinen-Türme (Mapper 115–119), Tunnel/Tunnelbaustelle (57/66), Lagerfeuer 58,
// Belagerungsgeräte/-zelte (94, 190–194, 211, 358), Ruinen 410–443 – sonst entstünden nach einem Einsturz keine Ruinen.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using R3;

namespace UcpDE
{
    internal static unsafe class Bresche
    {
        internal static int Gesperrt, Breschen;
        private struct Eintrag { public int X, Y, Bis; }
        private static readonly List<Eintrag> _liste = new List<Eintrag>();
        private static readonly Dictionary<int, (int X, int Y)> _graber = new Dictionary<int, (int, int)>();
        private static byte* _b;
        private static ConfigEntry<int> _sek, _radius;
        private static ConfigEntry<bool> _loggen;
        private static volatile int _takt;
        private static bool _fehler;
        private static int _zeilen;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _sek = cfg.Bind("Tunnels", "BreachBlockSeconds", 120, "For this long (game seconds) nothing may be built at a fresh tunnel breach.");
            _radius = cfg.Bind("Tunnels", "BreachRadius", 3, "Block radius (tiles) around the collapse spot.");
            _loggen = cfg.Bind("Tunnels", "BreachLog", false, "Write breaches and blocked build spots to the log (max 200 lines).");
            SimTakt.Anmelden("bresche", Takt, "o_breach_no_build");
            SHCDESE.EventAPI.BuildingR3EventHooks.OnPlacementValidation.Observable.Subscribe(Pruefen);
            Plugin.Log.LogInfo($"[o_breach_no_build] active: {_sek.Value} s, radius {_radius.Value}.");
        }

        // auch vom Abnahmetest aufgerufen
        internal static void Melden(int x, int y)
        {
            lock (_liste)
            {
                int bis = _takt + Math.Max(1, _sek.Value) * 40;
                for (int i = 0; i < _liste.Count; i++)
                    if (Math.Abs(_liste[i].X - x) <= 2 && Math.Abs(_liste[i].Y - y) <= 2) { _liste[i] = new Eintrag { X = _liste[i].X, Y = _liste[i].Y, Bis = bis }; return; }
                _liste.Add(new Eintrag { X = x, Y = y, Bis = bis });
                Breschen++;
            }
            if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_breach_no_build] Breach at {x},{y}"); }
        }

        private static void Takt(int takt)
        {
            _takt = takt;
            try
            {
                lock (_liste) _liste.RemoveAll(e => e.Bis < takt || e.Bis - takt > 100000);
                byte* ein = _b + 0x67E8400;
                int n = Math.Min(*(int*)ein, 0x4000);
                var lebend = new HashSet<int>();
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (*(short*)(e + 0x6E6) != 5 || *(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x918) != 4) continue;
                    int uid = *(int*)(e + 0x6F0);
                    lebend.Add(uid);
                    _graber[uid] = (*(short*)(e + 0x71C), *(short*)(e + 0x71E));
                }
                List<int> weg = null;
                foreach (var kv in _graber) if (!lebend.Contains(kv.Key)) (weg ??= new List<int>()).Add(kv.Key);
                if (weg != null)
                    foreach (int uid in weg) { var p = _graber[uid]; _graber.Remove(uid); Melden(p.X, p.Y); }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_breach_no_build] " + ex); }
            }
        }

        private static bool Ausgenommen(int m) =>
            (m >= 115 && m <= 119) || m == 57 || m == 58 || m == 66 || m == 94 || (m >= 190 && m <= 194) || m == 211 || m == 358 || (m >= 410 && m <= 443);

        private static void Pruefen(SHCDESE.EventAPI.Buildings.BuildingPlacementValidationEventArgs a)
        {
            try
            {
                if (_liste.Count == 0 || Ausgenommen((int)a.Mappers)) return;
                int r = Math.Max(0, _radius.Value) + 2;   // + halbe Gebäudegröße (Bauplatz = Ecke)
                bool treffer = false;
                lock (_liste)
                    foreach (var e in _liste)
                        if (Math.Abs(e.X - a.TileX) <= r && Math.Abs(e.Y - a.TileY) <= r) { treffer = true; break; }
                if (!treffer) return;
                a.CustomValidationRules = true;
                a.ForceBlockPlacementState = true;
                Gesperrt++;
                if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_breach_no_build] Build blocked: player {a.PlayerId} mapper {(int)a.Mappers} at {a.TileX},{a.TileY}"); }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_breach_no_build] " + ex); }
            }
        }
    }
}
