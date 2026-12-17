// ai_raid_targets – Raubziele der KI: Auswahl (RaidTargetPolicy), Kategorien (RaidFocus), Risiko (RaidRiskTolerance), Teilen (RaidGroupCount).
// Eigener Nachbau der aic-tactics-Felder (nur Schema/Anleitung gelesen). Nur KIs mit RaidTargetPolicy ≠ Native im lordjson-Block "aictactics".
// Das Spiel gibt jedem Raubtrupp (PB+0x4A08, 6 Plätze) ein Gebäude (Gr+0x64C/+0x650). Neues Ziel → wir wählen aus der Gebäudeliste des Opfers
// (PB+0x35BC, höchstens 100, Anzahl gleich dahinter +0x3684) neu und befehlen es mit derselben Spielfunktion 0x199C70 (Befehl 9). Erreichbarkeit: 0x0DECE0.
// Nebeneinander mit xCara_NearestRaidTargetDE: dessen Merker für den Trupp wird mitgesetzt, sonst lenkten sich beide gegenseitig um.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class KiRaub
    {
        internal static int Umgelenkt, Behalten, OhneZiel, Geteilt;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BefehlFn(IntPtr einheiten, int trupp, int befehl, int gebaeude, int id, int null5);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int AnFn(IntPtr pf, int einheit, int gebaeude, int* kachel);
        private static BefehlFn _befehl; private static AnFn _an;
        private static readonly int[,] _ziel = new int[9, 6], _id = new int[9, 6];
        private static readonly int[,] _erst = new int[9, 6];   // frühestens dann wieder ein Ziel suchen
        private static int _letzter = int.MaxValue;
        private static uint _zufall = 7;
        private static readonly Dictionary<int, (int X, int Y)> _zuletzt = new Dictionary<int, (int, int)>();   // RandomNearby: letztes Ziel je KI
        private static bool _fehler;
        // Kategorien nach Gebäudetyp (eStructs)
        private static readonly HashSet<int> Nahrung = new HashSet<int> { 7, 17, 18, 19, 22, 30, 31, 32, 33, 34 };
        private static readonly HashSet<int> Betriebe = new HashSet<int> { 3, 4, 5, 6, 12, 13, 14, 15, 16, 20, 21, 28 };
        private static readonly HashSet<int> Wertvoll = new HashSet<int> { 8, 9, 10, 11, 24, 25, 26, 35, 36, 37, 38 };

        internal static void Starten(IntPtr basis)
        {
            KiTrupps.Starten(basis);
            _befehl = (BefehlFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x199C70), typeof(BefehlFn));
            _an = (AnFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x0DECE0), typeof(AnFn));
            SimTakt.Anmelden("kiraub", Takt, "ai_raid_targets");
        }

        private static byte* Gebaeude(int n) => KiBurgring.B + KiBurgring.GEB + (long)n * 0x32C;
        private static string Feld(int p, string f, string sonst) { var b = KiTaktik.Block(p); return b != null && b.TryGetValue(f, out string w) ? w : sonst; }
        private static int Zahl(int p, string f, int sonst) => int.TryParse(Feld(p, f, ""), out int n) ? n : sonst;

        private static void Takt(int takt)
        {
            if (takt < _letzter) { Array.Clear(_ziel, 0, _ziel.Length); Array.Clear(_id, 0, _id.Length); Array.Clear(_erst, 0, _erst.Length); _zuletzt.Clear(); }
            _letzter = takt;
            KiTaktik.Takt(takt);
            if (takt % 20 != 13) return;
            try
            {
                for (int p = 1; p <= 8; p++)
                {
                    if (!KiBurgring.IstKi(p)) continue;
                    string art = Feld(p, "RaidTargetPolicy", "Native");
                    if (art.Equals("Native", StringComparison.OrdinalIgnoreCase)) { if (KiTrupps.Von(p, "raub").Count > 0) KiTrupps.EntlasseAlle(p, "raub"); continue; }
                    byte* s = KiBurgring.Spieler(p);
                    bool raubLaeuft = false;
                    for (int k = 0; k < 6; k++)
                    {
                        int t = *(short*)(s + 0x4A08 + 2 * k);
                        if (t <= 0 || t >= 0x2800) continue;
                        byte* tr = KiBurgring.Trupp(t);
                        if (*(int*)(tr + 0x34) != *(int*)(s + 0x4DC8 + 4 * k)) continue;
                        int z = *(short*)(tr + 0x64C), id = *(int*)(tr + 0x650);
                        if (z > 0) raubLaeuft = true;
                        if ((z == _ziel[p, k] && id == _id[p, k]) || takt < _erst[p, k]) continue;
                        _ziel[p, k] = z; _id[p, k] = id;
                        if (z <= 0 || *(int*)(Gebaeude(z) + 0x134) != id) continue;
                        Teilen(p, t);
                        int neu = Waehle(p, art, KiTrupps.Mitglieder(p, t), *(short*)(Gebaeude(z) + 0x132), z);
                        if (neu <= 0)
                        {
                            // alles zu gefährlich oder unerreichbar: heim, in 800 Takten neu versuchen
                            OhneZiel++; _ziel[p, k] = 0; _erst[p, k] = takt + 800;
                            if (Heim(p, t, out int hx, out int hy)) SHCDESE.API.GameTribeManagerAPI.Instance.IssueMoveHereCommand(t, hx, hy, false, 0, SHCDESE.Interop.Enums.TribeMoveType.NoChange);
                            continue;
                        }
                        if (neu == z) { Behalten++; continue; }
                        Los(t, neu);
                        *(short*)(tr + 0x64C) = (short)neu; *(int*)(tr + 0x650) = *(int*)(Gebaeude(neu) + 0x134);
                        _ziel[p, k] = neu; _id[p, k] = *(int*)(Gebaeude(neu) + 0x134);
                        Merker(p, k, neu, _id[p, k]);
                        Umgelenkt++;
                    }
                    // abgeteilte Gruppen: neues Ziel, wenn das alte weg ist; heim, wenn kein Raub mehr läuft
                    foreach (var a in KiTrupps.Von(p, "raub"))
                    {
                        if (!raubLaeuft) { KiTrupps.Entlassen(a); continue; }
                        if (a.A > 0 && *(int*)(Gebaeude(a.A) + 0x134) == a.B && *(short*)(Gebaeude(a.A) + 0x12C) == 2) continue;
                        int opfer = *(int*)(s + 0x2BD4), neu = KiBurgring.IstFeind(p, opfer) ? Waehle(p, art, a.Leute, opfer, 0) : 0;
                        if (neu <= 0) { KiTrupps.Entlassen(a); continue; }
                        a.A = neu; a.B = *(int*)(Gebaeude(neu) + 0x134);
                        Los(a.Trupp, neu);
                    }
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_raid_targets] " + ex); } }
        }

        private static void Los(int trupp, int gebaeude) => _befehl(new IntPtr(KiBurgring.B + KiBurgring.EIN), trupp, 9, gebaeude, *(int*)(Gebaeude(gebaeude) + 0x134), 0);

        private static bool Heim(int p, int t, out int x, out int y)
        {
            x = y = 0;
            int a = KiBurgring.Anfuehrer(t);
            if (a == 0 || !KiBurgring.Bergfried(p, out int kx, out int ky)) return false;
            byte* e = KiBurgring.Einheit(a);
            for (int r = 8; r <= 20; r++)
                for (int k = 0; k < 16; k++)
                {
                    x = kx + (int)Math.Round(Math.Cos(k * Math.PI / 8) * r); y = ky + (int)Math.Round(Math.Sin(k * Math.PI / 8) * r);
                    if (KiBurgring.Frei(KiBurgring.Kachel(x, y)) && KiBurgring.Erreichbar(p, *(short*)(e + 0x71C), *(short*)(e + 0x71E), x, y)) return true;
                }
            return false;
        }

        private static void Teilen(int p, int t)
        {
            int n = Math.Min(4, Zahl(p, "RaidGroupCount", 1)), min = Math.Max(1, Zahl(p, "RaidMinGroupSize", 4));
            var leute = KiTrupps.Mitglieder(p, t);
            int da = KiTrupps.Von(p, "raub").Count;
            for (int g = 1 + da; g < n; g++)
            {
                int groesse = leute.Count / (n - g + 1);
                if (groesse < min || leute.Count - groesse < min) return;
                var teil = leute.GetRange(leute.Count - groesse, groesse);
                teil.Remove(KiBurgring.Anfuehrer(t));
                leute.RemoveRange(leute.Count - groesse, groesse);
                if (KiTrupps.Abzweigen(p, teil, "raub", g) != null) Geteilt++;
            }
        }

        private static int Waehle(int p, string art, List<int> leute, int opfer, int altesZiel)
        {
            if (leute.Count == 0 || !KiBurgring.IstFeind(p, opfer)) return altesZiel;
            long sx = 0, sy = 0; int kraft = 0;
            foreach (int i in leute) { byte* e = KiBurgring.Einheit(i); sx += *(short*)(e + 0x71C); sy += *(short*)(e + 0x71E); kraft += KiBurgring.Kampfwert(*(short*)(e + 0x6E6)); }
            int mx = (int)(sx / leute.Count), my = (int)(sy / leute.Count);
            byte* os = KiBurgring.Spieler(opfer);
            var kand = new List<(int G, int D)>();
            for (int j = 0, n = Math.Min(*(int*)(os + 0x3684), 100); j < n; j++)
            {
                int g = *(short*)(os + 0x35BC + 2 * j);
                if (g <= 0) continue;
                byte* b = Gebaeude(g);
                if (*(short*)(b + 0x12C) != 2 || *(short*)(b + 0x31A) != 0 || *(short*)(b + 0x132) != opfer) continue;
                kand.Add((g, Math.Max(Math.Abs(*(short*)(b + 0x14A) - mx), Math.Abs(*(short*)(b + 0x14C) - my))));
            }
            // Kategorie auswürfeln (Prozente; der Rest zielt auf alles) oder fest
            var kat = Kategorie(p);
            if (kat != null) for (int c = 0; c < kand.Count; c++) if (kat.Contains(*(short*)(Gebaeude(kand[c].G) + 0x12E))) kand[c] = (kand[c].G, kand[c].D - 8);   // Vorliebe: bis zu 8 Kacheln Umweg
            bool zufall = art.Equals("RandomNearby", StringComparison.OrdinalIgnoreCase), opp = art.Equals("Opportunistic", StringComparison.OrdinalIgnoreCase);
            string risiko = Feld(p, "RaidRiskTolerance", "Medium");
            double grenze = risiko.Equals("Low", StringComparison.OrdinalIgnoreCase) ? 0.5 : risiko.Equals("High", StringComparison.OrdinalIgnoreCase) ? 2.0 : 1.0;
            var feinde = Feinde(p);
            int Gefahr(int g) { int x = *(short*)(Gebaeude(g) + 0x14A), y = *(short*)(Gebaeude(g) + 0x14C), v = 0; foreach (var f in feinde) if (Math.Max(Math.Abs(f.X - x), Math.Abs(f.Y - y)) <= 14) v += f.Wert; return v; }
            kand.Sort((a, b) => a.D.CompareTo(b.D));
            var gut = new List<(int G, double W)>();
            int geprueft = 0;
            foreach (var c in kand)
            {
                if (geprueft >= 24 || gut.Count >= 10) break;
                int gefahr = Gefahr(c.G);
                if (gefahr > kraft * grenze) continue;
                geprueft++;
                int hit = 0;
                if (_an(new IntPtr(KiBurgring.B + 0x60AD660), leute[0], c.G, &hit) <= 0) continue;
                gut.Add((c.G, c.D + (opp ? 60.0 * gefahr / Math.Max(1, kraft) : 0)));
                if (!zufall && !opp) break;   // NearestReachable
            }
            if (gut.Count == 0) return 0;
            if (zufall)
            {
                // nach dem ersten Zufallsziel erst die Nachbarn (≤ 12 Kacheln vom letzten Ziel), dann wieder würfeln
                if (_zuletzt.TryGetValue(p, out var alt))
                {
                    int nah = 0, ab = 13;
                    foreach (var c in gut) { byte* b = Gebaeude(c.G); int d = Math.Max(Math.Abs(*(short*)(b + 0x14A) - alt.X), Math.Abs(*(short*)(b + 0x14C) - alt.Y)); if (d < ab) { ab = d; nah = c.G; } }
                    if (nah > 0) { _zuletzt[p] = (*(short*)(Gebaeude(nah) + 0x14A), *(short*)(Gebaeude(nah) + 0x14C)); return nah; }
                }
                _zufall = _zufall * 1664525u + 1013904223u + (uint)_letzter; int w = gut[(int)((_zufall >> 8) % (uint)gut.Count)].G;
                _zuletzt[p] = (*(short*)(Gebaeude(w) + 0x14A), *(short*)(Gebaeude(w) + 0x14C));
                return w;
            }
            gut.Sort((a, b) => a.W.CompareTo(b.W));
            return gut[0].G;
        }

        private static List<(int X, int Y, int Wert)> Feinde(int p)
        {
            var l = new List<(int, int, int)>();
            for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
            {
                byte* e = KiBurgring.Einheit(i);
                int typ = *(short*)(e + 0x6E6);
                if (*(short*)(e + 0x6E4) == 2 && *(short*)(e + 0x8F8) == 0 && KiTrupps.Kaempfer(typ) && KiBurgring.IstFeind(p, *(short*)(e + 0x6EE))) l.Add((*(short*)(e + 0x71C), *(short*)(e + 0x71E), KiBurgring.Kampfwert(typ)));
            }
            return l;
        }

        private static HashSet<int> Kategorie(int p)
        {
            string fest = Feld(p, "RaidFocus", "");
            if (fest.Equals("Food", StringComparison.OrdinalIgnoreCase)) return Nahrung;
            if (fest.Equals("Industry", StringComparison.OrdinalIgnoreCase)) return Betriebe;
            if (fest.Equals("HighValue", StringComparison.OrdinalIgnoreCase)) return Wertvoll;
            int f = Zahl(p, "Food", 0), i = Zahl(p, "Industry", 0), h = Zahl(p, "HighValue", 0);
            if (f + i + h <= 0) return null;
            _zufall = _zufall * 1664525u + 1013904223u + (uint)_letzter;
            int z = (int)((_zufall >> 8) % 100);
            return z < f ? Nahrung : z < f + i ? Betriebe : z < f + i + h ? Wertvoll : null;
        }

        private static int[,] _nSeen, _nId; private static bool _gesucht;
        private static void Merker(int p, int k, int ziel, int id)
        {
            if (!_gesucht)
            {
                _gesucht = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("xCara.NearestRaidTargetDE.Raid");
                    if (t == null) continue;
                    _nSeen = t.GetField("_seen", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as int[,];
                    _nId = t.GetField("_seenId", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as int[,];
                    break;
                }
            }
            if (_nSeen == null || _nId == null) return;
            _nSeen[p, k] = ziel; _nId[p, k] = id;
        }
    }
}
