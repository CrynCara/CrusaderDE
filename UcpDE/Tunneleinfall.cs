// o_tunnel_cave_in – der Tunnel fällt vom Ziel her zum Eingang hin ein, der Boden liegt danach wieder wie vorher.
// Idee wie UCP3 „Improved Tunnelers“ („The tunnel falls in from the far end“, „The ground is put back properly“), eigene
// Umsetzung nur nach der Beschreibung und dem DE-Spielcode:
// 0x185240(Einheiten, Nr) lässt den Tunnelweg einstürzen (Aufrufe 0x12EE98 Ankunft auf Schutt, 0x12F0C9 Einsturz am Ziel, 0x7F651
// Eingang zerstört): alle Wegkacheln in EINEM Takt, Boden −2 im 3×3, Wegkachel auf Höhe 0, Gebäude auf dem Weg 5 Schaden.
// Hook am Funktionsanfang: C# liest den Weg (Start +0x724/+0x726, +0x754 Schritte, Richtungen je 4 Bit ab 0x7338278 + Nr·1000),
// merkt ihn als Auftrag und überspringt das Original. Im Simulationstakt fallen je Takt [Tunnel] EinfallTempo Kacheln ein, beginnend
// am Ziel: angehobener Boden im 3×3 sinkt über 0x70D60 (Spielfunktion „Kachel heben“, mit Wegekarten) auf die Grundhöhe 0x4E2B870;
// gegnerische Wirtschaftsgebäude im Umkreis EinfallUmkreis bekommen je Tunnel einmal EinfallSchaden über 0x7EB00.
// Läuft der Simulationstakt nicht (APIShared fehlt), bleibt es beim Original. Aufträge stehen nicht im Spielstand.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Tunneleinfall
    {
        private sealed class Auftrag
        {
            public readonly List<(int k, int x, int y)> Weg = new List<(int, int, int)>();
            public readonly HashSet<int> Getroffen = new HashSet<int>();
            public int Naechster, Spieler;
        }

        // für den Abnahmetest
        internal static int Tunnel, Kacheln, BodenZurueck, Getroffen;
        internal static readonly List<int> Reihenfolge = new List<int>();   // Wegindex je eingefallener Kachel (höchstens 4000)
        internal static readonly List<int> Takte = new List<int>();         // dazu der Simulationstakt

        private const long EIN = 0x67E8400, GEB = 0x64CCBB0, KARTE = 0x405EDB0, BIDS = 0x4B6AA50, HOEHE = 0x4DDD350, GRUND = 0x4E2B870, WEGE = 0x7338278;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RueckrufFn(int einheit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void HebenFn(IntPtr karte, int kachel, int x, int y, int hoehe);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SchadenFn(IntPtr karte, int kachel, int x, int y, int schaden, int sonder, int spieler, int art, int einheit);
        private static byte* _b;
        private static RueckrufFn _rueckruf;
        private static HebenFn _heben;
        private static SchadenFn _schaden;
        private static ConfigEntry<int> _tempo, _umkreis, _menge;
        private static ConfigEntry<bool> _log;
        private static readonly List<Auftrag> _auftraege = new List<Auftrag>();
        private static bool _fehler;
        private static int _zeilen, _letzterTakt = int.MaxValue;
        private static volatile bool _taktLaeuft;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _tempo = cfg.Bind("Tunnels", "CaveInSpeed", 2, new ConfigDescription("o_tunnel_cave_in: this many tunnel tiles cave in per simulation tick (smaller = slower).", new AcceptableValueRange<int>(1, 100)));
            _umkreis = cfg.Bind("Tunnels", "CaveInRadius", 2, new ConfigDescription("o_tunnel_cave_in: enemy economy buildings this far (tiles) next to the tunnel take damage. 0 = none.", new AcceptableValueRange<int>(0, 8)));
            _menge = cfg.Bind("Tunnels", "CaveInDamage", 60, new ConfigDescription("o_tunnel_cave_in: damage per building next to the tunnel (once per tunnel).", new AcceptableValueRange<int>(0, 5000)));
            _log = cfg.Bind("Tunnels", "CaveInLog", false, "o_tunnel_cave_in: write cave-ins to the log (max 200 lines).");
            _heben = (HebenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x70D60), typeof(HebenFn));
            _schaden = (SchadenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x7EB00), typeof(SchadenFn));
            _rueckruf = Einsturz;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_rueckruf).ToInt64();
            SimTakt.Anmelden("tunneleinfall", Takt, "o_tunnel_cave_in");
        }

        private static int Kachel(int x, int y)
        {
            if ((uint)x >= 800 || (uint)y >= 800 || _b[0x3A11EA4 + y * 800 + x] == 0) return 0;
            return *(int*)(_b + 0x402FF2C + y * 12) + x;
        }

        // 1 = übernommen (Original überspringen), 0 = Original
        private static int Einsturz(int u)
        {
            try
            {
                if (!_taktLaeuft || u <= 0 || u >= 0x4000) return 0;
                byte* e = _b + EIN + (long)u * 0x490;
                int schritte = *(short*)(e + 0x754), x = *(short*)(e + 0x724), y = *(short*)(e + 0x726);
                if (schritte < 0 || schritte > 2000) return 0;
                if (schritte == 0) return 1;   // Original tut dann auch nichts
                var a = new Auftrag { Spieler = *(short*)(e + 0x6EE) };
                byte* weg = _b + WEGE + (long)u * 1000;
                for (int i = 0; i <= schritte; i++)
                {
                    int k = Kachel(x, y);
                    if (k <= 0) break;
                    a.Weg.Add((k, x, y));
                    if (i == schritte) break;
                    int r = (i & 1) == 0 ? weg[i >> 1] & 0xF : weg[i >> 1] >> 4;
                    if (r > 7) break;
                    x += *(int*)(_b + 0x2D2E50 + r * 8);
                    y += *(int*)(_b + 0x2D2E54 + r * 8);
                }
                if (a.Weg.Count == 0) return 0;
                a.Naechster = a.Weg.Count - 1;
                _auftraege.Add(a);
                Tunnel++;
                if (_log.Value && _zeilen++ < 200)
                    Plugin.Log.LogInfo($"[o_tunnel_cave_in] tunnel of player {a.Spieler} ({a.Weg.Count} tiles) caves in: {a.Weg[a.Naechster].x},{a.Weg[a.Naechster].y} → {a.Weg[0].x},{a.Weg[0].y}");
                return 1;
            }
            catch (Exception ex) { Melden(ex); return 0; }
        }

        private static void Melden(Exception ex)
        {
            if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tunnel_cave_in] " + ex); }
        }

        private static void Takt(int takt)
        {
            try
            {
                _taktLaeuft = true;
                if (takt < _letzterTakt) { _auftraege.Clear(); lock (Reihenfolge) { Reihenfolge.Clear(); Takte.Clear(); } }
                _letzterTakt = takt;
                for (int n = _auftraege.Count - 1; n >= 0; n--)
                {
                    var a = _auftraege[n];
                    for (int t = 0; t < _tempo.Value && a.Naechster >= 0; t++)
                    {
                        var f = a.Weg[a.Naechster];
                        lock (Reihenfolge) if (Reihenfolge.Count < 4000) { Reihenfolge.Add(a.Naechster); Takte.Add(takt); }
                        a.Naechster--;
                        Kacheln++;
                        Boden(f.x, f.y);
                        if (_umkreis.Value > 0 && _menge.Value > 0) Beben(a, f.x, f.y);
                    }
                    if (a.Naechster < 0) _auftraege.RemoveAt(n);
                }
            }
            catch (Exception ex) { _auftraege.Clear(); Melden(ex); }
        }

        // angehobenen Boden auf die Grundhöhe senken; Mauern, Gebäude, Wasser usw. lässt 0x70D60 selbst in Ruhe (Flags 0x703005B1)
        private static void Boden(int mx, int my)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int k = Kachel(mx + dx, my + dy);
                    if (k <= 0) continue;
                    int h = _b[HOEHE + k], g = _b[GRUND + k];
                    if (h <= g) continue;
                    _heben(new IntPtr(_b + KARTE), k, mx + dx, my + dy, g - h);
                    if (_b[HOEHE + k] == g) BodenZurueck++;
                }
        }

        // Bergfried, Tore, Türme, Ruinen, Tunneleingänge, Zelte und Bergfriedtüren bleiben verschont
        private static bool Stadt(int typ) => typ > 0 && typ < 100 && !((typ >= 40 && typ <= 50) || typ == 54 || typ == 60 || typ == 61 || (typ >= 69 && typ <= 90))
            && *(int*)(_b + 0x2E6710 + typ * 4) != 0;

        private static int Team(int p) => *(int*)(_b + 0x37EDF3C + p * 4);

        private static void Beben(Auftrag a, int mx, int my)
        {
            if (a.Spieler < 1 || a.Spieler > 8) return;
            int r = _umkreis.Value;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int k = Kachel(mx + dx, my + dy);
                    if (k <= 0) continue;
                    int nr = *(short*)(_b + BIDS + (long)k * 2);
                    if (nr <= 0 || a.Getroffen.Contains(nr)) continue;
                    byte* g = _b + GEB + (long)nr * 0x32C;
                    int p = *(short*)(g + 0x132);
                    if (*(short*)(g + 0x12C) != 2 || p < 1 || p > 8 || Team(p) == Team(a.Spieler)) continue;
                    if (!Stadt(*(short*)(g + 0x12E))) continue;
                    a.Getroffen.Add(nr);
                    _schaden(new IntPtr(_b + KARTE), k, mx + dx, my + dy, _menge.Value, 0, a.Spieler, 0, 0);
                    Getroffen++;
                }
        }
    }
}
