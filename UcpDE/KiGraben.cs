// ai_moat_repair – the AI digs its own moat again where an enemy filled it in (own work, from the DE code only).
// The game keeps a moat list (map object 0x405EDB0 + 0x1F3EE30, 16 bytes each: tile, x +4, y +6, owner +0xC; count +0x2038E30). When troops have
// filled a tile (0x69470), its entry is deleted (0x61E70), so the AI forgets it. Everything else is already there: as long as the list holds
// undug tiles of the AI (0x618D0), it recruits moat diggers up to its quota (0x40919, AIC moat_diggers) – this also replaces fallen ones – and
// sends them digging (0x3E700). So this module only remembers the finished moat tiles and enters lost ones again as "planned" (0x59210, flag
// 0x4000, like the moat brush 0x704DA) once the castle has been quiet for a while. Lords without moat diggers are left alone.
// Tiles that were already filled in when a game is loaded are not known any more.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class KiGraben
    {
        internal static int Gemerkt, Verloren, NeuGeplant;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PlanFn(IntPtr karte, int spieler, int x, int y, int fertig, int uebernehmen);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void WegFn(IntPtr pf, int y, int kachel);
        private static PlanFn _plan; private static WegFn _weg;
        private static ConfigEntry<int> _ruhe; private static ConfigEntry<bool> _log;
        private static readonly Dictionary<int, (int X, int Y)>[] _graben = new Dictionary<int, (int, int)>[9];
        private static readonly int[] _unruhe = new int[9];
        private static int _letzter = int.MaxValue, _zeilen;
        private static bool _fehler;
        private const long KARTE = 0x405EDB0, LISTE = KARTE + 0x1F3EE30, ZAHL = KARTE + 0x2038E30, FLAGS = 0x48F71B0;
        private const int FERTIG = 0x40000000, GEPLANT = 0x4000;
        // gesperrt wie beim Grabenpinsel 0x70403: Meer, Fluss, Furt, Fels, Mauer, Gebäude, Pech …
        private const int GESPERRT = 0x1 | 0x4 | 0x80 | 0x100 | 0x400 | 0x20000 | 0x80000 | 0x100000 | 0x200000 | 0x10000000 | 0x20000000 | FERTIG | GEPLANT;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            KiBurgring.Starten(basis);
            byte* b = KiBurgring.B;
            _plan = (PlanFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + 0x59210), typeof(PlanFn));
            _weg = (WegFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(b + 0xD90D0), typeof(WegFn));
            _ruhe = cfg.Bind("MoatRepair", "QuietSeconds", 30, new ConfigDescription("ai_moat_repair: no enemies near the keep for this many game seconds before filled-in moat is planned again.", new AcceptableValueRange<int>(5, 600)));
            _log = cfg.Bind("MoatRepair", "Log", true, "ai_moat_repair: log moat tiles that are planned again (max 200 lines).");
            for (int p = 0; p < 9; p++) _graben[p] = new Dictionary<int, (int, int)>();
            SimTakt.Anmelden("kigraben", Takt, "ai_moat_repair");
        }

        private static void Takt(int takt)
        {
            if (takt < _letzter) for (int p = 0; p < 9; p++) { _graben[p].Clear(); _unruhe[p] = takt; }   // neue Mission / geladen
            _letzter = takt;
            if (takt % 100 != 57) return;
            try
            {
                byte* b = KiBurgring.B;
                int n = Math.Min(*(int*)(b + ZAHL), 0xFA00);
                for (int i = 1; i < n; i++)
                {
                    byte* e = b + LISTE + (long)i * 16;
                    int p = e[12], t = *(int*)e;
                    if (p < 1 || p > 8 || t <= 0 || t >= 0x4E520 || (*(int*)(b + FLAGS + (long)t * 4) & FERTIG) == 0) continue;
                    if (!_graben[p].ContainsKey(t)) { _graben[p][t] = (*(short*)(e + 4), *(short*)(e + 6)); Gemerkt++; }
                }
                for (int p = 1; p <= 8; p++)
                {
                    byte* s = KiBurgring.Spieler(p);
                    if (_graben[p].Count == 0 || !KiBurgring.IstKi(p) || *(int*)(s + 0x2300) <= 0) continue;
                    if (*(int*)(s + 0x3820) != 0 || *(int*)(s + 0x38E0) > 0) { _unruhe[p] = takt; continue; }   // bedroht oder Feinde beim Bergfried
                    if (takt - _unruhe[p] < _ruhe.Value * 40) continue;
                    if (*(int*)(b + 0x404C950 + (long)(*(int*)(s + 0x2300) - 1) * 0x5E4 + 0x160) <= 0) continue;   // Lord ohne Grabenarbeiter
                    Planen(p);
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_moat_repair] " + ex); } }
        }

        private static void Planen(int p)
        {
            byte* b = KiBurgring.B; int neu = 0; List<int> weg = null;
            foreach (var kv in _graben[p])
            {
                int t = kv.Key, f = *(int*)(b + FLAGS + (long)t * 4);
                if ((f & (FERTIG | GEPLANT)) != 0) continue;   // steht noch oder ist schon geplant
                if ((f & GESPERRT) != 0 || *(short*)(b + 0x4B6AA50 + (long)t * 2) != 0 || *(short*)(b + 0x4ACE010 + (long)t * 2) != 0)
                { (weg = weg ?? new List<int>()).Add(t); continue; }   // inzwischen verbaut: vergessen
                if (neu >= 40) break;
                if (_plan(new IntPtr(b + KARTE), p, kv.Value.X, kv.Value.Y, 0, 0) == 0) continue;
                *(int*)(b + FLAGS + (long)t * 4) |= GEPLANT;
                _weg(new IntPtr(b + 0x60AD660), kv.Value.Y, t);
                neu++;
            }
            if (weg != null) { foreach (int t in weg) _graben[p].Remove(t); Verloren += weg.Count; }
            NeuGeplant += neu;
            if (neu > 0 && _log.Value && _zeilen++ < 200) Plugin.Log.LogInfo($"[ai_moat_repair] player {p}: {neu} filled-in moat tiles planned again.");
        }
    }
}
