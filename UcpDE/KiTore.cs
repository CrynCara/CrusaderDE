// Torhäuser für verbündete Hilfstruppen offen halten (Nachbau von aic-tactics AllyReliefGates, nur Anleitung gelesen).
// Grundlage daten\261210_RE_Torhaus_Hilfe.md: SE-Ereignis OnGatehouseQuery (Pre) mit ShouldClose = false für gehaltene Tore; dazu im Takt die
// Wartezeit +0x31C = 0 und bei geschlossenem Tor (+0x2FE = 2) der Befehl „öffnen“ (+0x2FF = 0xB). Animation und Wege macht das Spiel.
// Von Hand geschlossene (+0x314 < 0) oder eroberte Tore (+0x322) bleiben unberührt. Nach der Frist schließt das Spiel selbst wieder.
using System;
using System.Collections.Generic;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;

namespace UcpDE
{
    internal static unsafe class KiTore
    {
        internal static int Gehalten, Geoeffnet;
        private static readonly Dictionary<int, (int Id, int Bis)> _tore = new Dictionary<int, (int, int)>();   // Gebäude → GlobalId, Frist
        private static bool _an;
        private static int _letzter = int.MaxValue;

        internal static void Starten()
        {
            if (_an) return;
            _an = true;
            BuildingR3EventHooks.OnGatehouseQuery.Observable.Subscribe(e =>
            {
                if (_tore.Count > 0 && e.Phase == EventHookPhase.Pre && _tore.ContainsKey(e.BuildingId)) e.ShouldClose = false;
            });
            SimTakt.Anmelden("kitore", Takt, "KiTore");
        }

        private static byte* G(int n) => KiBurgring.B + KiBurgring.GEB + (long)n * 0x32C;

        internal static void Halten(int tor, int bis)
        {
            if (tor <= 0) return;
            if (!_tore.ContainsKey(tor)) Gehalten++;
            _tore[tor] = (*(int*)(G(tor) + 0x134), bis);
        }

        private static void Takt(int takt)
        {
            if (takt < _letzter) _tore.Clear();
            _letzter = takt;
            if (_tore.Count == 0) return;
            foreach (int n in new List<int>(_tore.Keys))
            {
                byte* g = G(n);
                if (takt > _tore[n].Bis || *(short*)(g + 0x12C) != 2 || *(int*)(g + 0x134) != _tore[n].Id || *(short*)(g + 0x322) != 0 || *(short*)(g + 0x314) < 0) { _tore.Remove(n); continue; }
                *(short*)(g + 0x31C) = 0;
                if (g[0x2FE] == 2 && g[0x2FF] != 0xB && g[0x2FF] != 0xC) { g[0x2FF] = 0xB; Geoeffnet++; }
            }
        }

        // nächstes Torhaus von Spieler a, dessen eine Tür die Einheit erreicht: diese Tür = außen
        internal static int Naechstes(int helfer, int a, int ux, int uy, out int x, out int y)
        {
            x = y = 0;
            int best = 0, ab = int.MaxValue, n = Math.Min(*(int*)(KiBurgring.B + KiBurgring.GEB + 0x50), 20000);
            for (int i = 1; i < n; i++)
            {
                byte* g = G(i);
                int typ = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) != 2 || *(short*)(g + 0x132) != a || typ < 45 || typ > 47 || *(short*)(g + 0x322) != 0 || *(short*)(g + 0x314) < 0) continue;
                byte* r = KiBurgring.B + 0x60AD660 + (long)*(short*)(g + 0x32E) * 0x204;
                for (int t = 0; t < 2; t++)
                {
                    int tx = *(int*)(r + (t == 0 ? 0x2040 : 0x204C)), ty = *(int*)(r + (t == 0 ? 0x2044 : 0x2050));
                    if (!KiBurgring.Erreichbar(helfer, ux, uy, tx, ty)) continue;
                    int d = Math.Max(Math.Abs(tx - ux), Math.Abs(ty - uy));
                    if (d < ab) { ab = d; best = i; x = tx; y = ty; }
                }
            }
            return best;
        }

        internal static bool Nahe(int tor, List<int> leute, int weite)
        {
            byte* g = G(tor);
            int x = *(short*)(g + 0x14A) + 3, y = *(short*)(g + 0x14C) + 3;
            return leute.Exists(i => Math.Max(Math.Abs(*(short*)(KiBurgring.Einheit(i) + 0x71C) - x), Math.Abs(*(short*)(KiBurgring.Einheit(i) + 0x71E) - y)) <= weite);
        }
    }
}
