// o_outpost_control – Außenposten einstellen (Stufe 1, für alle Außenposten gleich).
// Idee wie UCP3 „Outpost Control“ (Krarilotus), eigene Umsetzung nach daten\261208_RE_Mauerreparatur_Aussenposten.md (Teil B):
// Update 0xABB90 (Außenposten europ. 106, arab. 107, Beduinen 2).
//  - Verteidiger: Soll-Zahl +0x303 (Vanilla 6–7, nativ höchstens 8 Plätze), Takt +0x2F6 (1200), Typ fest im Code (ac02d) → Hook H1.
//  - Wellenabstand: Schwelle 2000 − +0x372 mit Mindestwerten 600/400/100 → Hook H3 (0xAC51B) liefert eigene Schwelle.
//  - Rekrutentakt in der Welle: Hook H4 (0xAC8D4).
//  - Wellengröße: Hook H5 (0xAC805) – Wachstum in % je Welle (eigener Zähler je Außenposten-GlobalId).
// Werte 0 = Vanilla. Alle Rückrufe deterministisch (nur Einstellungen und Spielfelder).
// Stufe 2 (09.12.): Werte je Außenposten aus BepInEx\config\xcara.ucpde.aussenposten.txt, eine Zeile je Eintrag, z. B.
//   Karte=*; X=400; Y=300; Radius=6; Spieler=0; Typ=27; Zahl=4; Takt=600; Abstand=1000; Rekruten=10; Wachstum=50
// Karte = Kartenname (GameData.currentMapName, * = alle), X/Y/Radius = Lage des Außenpostens (Gebäude +0x14A/+0x14C, Kacheln),
// Stufe 3 (11.12.): Beim Speichern (Spielstand und Karteneditor) kommen die Werte der vorhandenen Außenposten mit in die Datei
// (Spielstand.cs, Eintrag „posten“), in Spielständen auch die Wellenzähler. Die Textdatei hat Vorrang vor dem Gespeicherten.
// Spieler = Besitzer (0 = alle). Fehlende oder 0-Werte → globale [Aussenposten]-Werte. Die Datei wird bei Änderung neu gelesen.
using System;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Aussenposten
    {
        internal static int TypGesetzt, Abstaende, Takte, Wellen;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Fn2(int gebaeude, int wert);
        private static byte* _b;
        private static Fn2 _typ, _abstand, _takt, _groesse;
        private static ConfigEntry<int> _vTypE, _vTypA, _vTypB, _vZahl, _vTakt, _wAbstand, _rTakt, _wachstum;
        private static readonly Dictionary<int, int> _wellen = new Dictionary<int, int>();
        private static bool _fehler;
        private static int _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis, long typZelle, long abstandZelle, long taktZelle, long groesseZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            const string a = "Outposts";
            _vTypE = cfg.Bind(a, "DefenderType_European", 0, "Unit type of the defenders of European outposts (0 = game: archer 22; e.g. 23 crossbow, 24 spear, 27 sword).");
            _vTypA = cfg.Bind(a, "DefenderType_Arabian", 0, "Unit type of the defenders of Arabian outposts (0 = game: Arab bow 70; e.g. 72 slinger, 75 Arab sword).");
            _vTypB = cfg.Bind(a, "DefenderType_Bedouin", 0, "Unit type of the defenders of Bedouin camps (0 = game: skirmisher 82).");
            _vZahl = cfg.Bind(a, "DefenderCount", 0, new ConfigDescription("Defenders per outpost (0 = game: 6-7; 1-8).", new AcceptableValueRange<int>(0, 8)));
            _vTakt = cfg.Bind(a, "DefenderTicks", 0, "Ticks between two new defenders (0 = game: 1200 = 30 s).");
            _wAbstand = cfg.Bind(a, "WaveInterval", 0, "Ticks between two waves (0 = game: 2000, gets shorter with each wave, never below 600).");
            _rTakt = cfg.Bind(a, "RecruitTicks", 0, "Ticks between two recruits of a wave (0 = game).");
            _wachstum = cfg.Bind(a, "WaveGrowthPercent", 0, "Each wave is this many percent larger than the previous one (0 = game: same size).");
            _typ = Typ; _abstand = Abstand; _takt = Takt2; _groesse = Groesse;
            *(long*)typZelle = Marshal.GetFunctionPointerForDelegate(_typ).ToInt64();
            *(long*)abstandZelle = Marshal.GetFunctionPointerForDelegate(_abstand).ToInt64();
            *(long*)taktZelle = Marshal.GetFunctionPointerForDelegate(_takt).ToInt64();
            *(long*)groesseZelle = Marshal.GetFunctionPointerForDelegate(_groesse).ToInt64();
            Lesen();
            SimTakt.Anmelden("aussenposten", Takt, "o_outpost_control");
            Plugin.Log.LogInfo($"[o_outpost_control] active: type {_vTypE.Value}/{_vTypA.Value}/{_vTypB.Value}, count {_vZahl.Value}, tick {_vTakt.Value}, interval {_wAbstand.Value}, recruits {_rTakt.Value}, growth {_wachstum.Value} %.");
        }

        private static byte* G(int nr) => _b + 0x64CCBB0 + (long)nr * 0x32C;

        // ---------------------------------------------------------------- Stufe 2: Werte je Außenposten
        private sealed class Eintrag { public string Karte = "*"; public int X, Y, Radius = 6, Spieler, Typ, Zahl, Takt, Abstand, Rekruten, Wachstum, Aufgaben = -1, Anschluss = -1; }
        private static List<Eintrag> _eintraege = new List<Eintrag>();
        private static DateTime _dateiZeit;
        private static string _datei;
        private static string _karte = "";
        internal static int Treffer;

        private static void Lesen()
        {
            try
            {
                if (_datei == null) _datei = Namen.Datei(BepInEx.Paths.ConfigPath, "xcara.ucpde.outposts.txt", "xcara.ucpde.aussenposten.txt");
                if (!System.IO.File.Exists(_datei)) { if (_eintraege.Count > 0) _eintraege = new List<Eintrag>(); return; }
                var zeit = System.IO.File.GetLastWriteTimeUtc(_datei);
                if (zeit == _dateiZeit) return;
                _dateiZeit = zeit;
                var liste = new List<Eintrag>();
                foreach (string zeile in System.IO.File.ReadAllLines(_datei))
                {
                    string z = zeile.Trim();
                    if (z.Length == 0 || z.StartsWith("#")) continue;
                    liste.Add(Zeile(z));
                }
                _eintraege = liste;
                Plugin.Log.LogInfo($"[o_outpost_control] {liste.Count} entries per outpost read from {_datei}.");
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[o_outpost_control] Per-outpost file: " + ex.Message); }
        }

        private static Eintrag Zeile(string z)
        {
            var e = new Eintrag();
            foreach (string teil in z.Split(';'))
            {
                int i = teil.IndexOf('=');
                if (i <= 0) continue;
                string k = Namen.Feld(teil.Substring(0, i).Trim().ToLowerInvariant()), v = teil.Substring(i + 1).Trim();
                if (k == "karte") { e.Karte = v; continue; }
                if (!int.TryParse(v, out int n)) continue;
                switch (k)
                {
                    case "x": e.X = n; break; case "y": e.Y = n; break; case "radius": e.Radius = n; break; case "spieler": e.Spieler = n; break;
                    case "typ": e.Typ = n; break; case "zahl": e.Zahl = Math.Min(8, n); break; case "takt": e.Takt = n; break;
                    case "abstand": e.Abstand = n; break; case "rekruten": e.Rekruten = n; break; case "wachstum": e.Wachstum = n; break;
                    case "aufgaben": e.Aufgaben = n; break; case "anschluss": e.Anschluss = n; break;
                }
            }
            return e;
        }

        private static Eintrag Fuer(int nr)
        {
            var l = _eintraege;
            return l.Count == 0 && _gespeichert.Count == 0 ? null : Suchen(l, nr, _karte, null) ?? Suchen(_gespeichert, nr, _karte, null);
        }

        private static Eintrag Suchen(List<Eintrag> l, int nr, string karte, string karte2)
        {
            byte* g = G(nr);
            int x = *(short*)(g + 0x14A), y = *(short*)(g + 0x14C), p = *(short*)(g + 0x132);
            foreach (var e in l)
            {
                if (e.Karte != "*" && !string.Equals(e.Karte, karte, StringComparison.OrdinalIgnoreCase) && !string.Equals(e.Karte, karte2, StringComparison.OrdinalIgnoreCase)) continue;
                if (e.Spieler != 0 && e.Spieler != p) continue;
                if (Math.Abs(x - e.X) > e.Radius || Math.Abs(y - e.Y) > e.Radius) continue;
                return e;
            }
            return null;
        }

        // ---------------------------------------------------------------- Stufe 3: Karte/Spielstand
        private static volatile List<Eintrag> _gespeichert = new List<Eintrag>();   // aus der geladenen Datei
        private static Dictionary<int, int> _ladung;                                // Wellenzähler, gelten ab dem ersten Takt

        internal static void Anmelden() =>
            Spielstand.Anmelden("o_outpost_control", "xcara.ucpde.aussenposten", true, new[] { "posten", "wellen" }, Sichern, Laden);

        // Speicher-Thread; null = nichts zu sichern (ein Karteneintrag entsteht nur, wenn es Werte gibt)
        private static Dictionary<string, string> Sichern(bool karte, string datei)
        {
            if (_b == null) return null;
            Lesen();
            string name = "", name2 = null;
            try { name = global::GameData.Instance?.currentMapName ?? ""; } catch { }
            try { name2 = System.IO.Path.GetFileNameWithoutExtension(datei); } catch { }
            var sb = new StringBuilder();
            int anzahl = Math.Min(*(int*)(_b + 0x64CCBB0 + 0x50), 20000);
            for (int i = 1; i < anzahl; i++)
            {
                byte* g = G(i);
                int typ = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) == 0 || (typ != 106 && typ != 107 && typ != 2)) continue;
                var e = Suchen(_eintraege, i, name, name2) ?? Suchen(_gespeichert, i, name, name2);
                if (e == null) continue;
                sb.Append($"X={*(short*)(g + 0x14A)};Y={*(short*)(g + 0x14C)};Radius=2;Spieler={e.Spieler};Typ={e.Typ};Zahl={e.Zahl};Takt={e.Takt};Abstand={e.Abstand};Rekruten={e.Rekruten};Wachstum={e.Wachstum};Aufgaben={e.Aufgaben};Anschluss={e.Anschluss}\n");
            }
            var d = new Dictionary<string, string>();
            if (sb.Length > 0) d["posten"] = sb.ToString();
            if (!karte)
                lock (_wellen)
                {
                    var w = new StringBuilder();
                    foreach (var kv in _ladung ?? _wellen) w.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
                    if (w.Length > 0) d["wellen"] = w.ToString();
                }
            return d.Count == 0 && _gespeichert.Count == 0 ? null : d;
        }

        private static void Laden(Dictionary<string, string> d)
        {
            var liste = new List<Eintrag>();
            if (d.TryGetValue("posten", out string text))
                foreach (string z in text.Split('\n')) if (z.Trim().Length > 0) liste.Add(Zeile(z));
            var wellen = new Dictionary<int, int>();
            if (d.TryGetValue("wellen", out text))
                foreach (string z in text.Split('\n'))
                {
                    var kv = z.Split('=');
                    if (kv.Length == 2 && int.TryParse(kv[0], out int gid) && int.TryParse(kv[1], out int n)) wellen[gid] = n;
                }
            _gespeichert = liste;
            lock (_wellen) _ladung = wellen;
            if (liste.Count > 0) Plugin.Log.LogInfo($"[o_outpost_control] {liste.Count} outpost entries loaded from map/save.");
        }

        // für o_outpost_jobs: Aufgaben/Anschluss je Außenposten (-1 = nicht angegeben; die Datei liest nur o_outpost_control)
        internal static int Wellenwert(int nr, bool anschluss)
        {
            var e = _b == null ? null : Fuer(nr);
            return e == null ? -1 : anschluss ? e.Anschluss : e.Aufgaben;
        }

        // H1: Verteidigertyp (≤ 0 = Spiel)
        private static int Typ(int nr, int bauTyp)
        {
            var e = Fuer(nr);
            int t = e != null && e.Typ > 0 ? e.Typ : bauTyp == 106 ? _vTypE.Value : bauTyp == 107 ? _vTypA.Value : bauTyp == 2 ? _vTypB.Value : 0;
            if (e != null && e.Typ > 0) Treffer++;
            if (t > 0) TypGesetzt++;
            return t;
        }

        // H3: Wellenabstand (Rückgabe = Schwelle)
        private static int Abstand(int nr, int vanilla)
        {
            var e = Fuer(nr);
            int w = e != null && e.Abstand > 0 ? e.Abstand : _wAbstand.Value;
            if (w <= 0) return vanilla;
            Abstaende++;
            return Math.Max(40, w);
        }

        // H4: Rekrutentakt (Rückgabe = Schwelle)
        private static int Takt2(int nr, int vanilla)
        {
            var e = Fuer(nr);
            int w = e != null && e.Rekruten > 0 ? e.Rekruten : _rTakt.Value;
            if (w <= 0) return vanilla;
            Takte++;
            return Math.Max(1, w);
        }

        // H5: Wellengröße
        private static int Groesse(int nr, int vanilla)
        {
            try
            {
                int gid = *(int*)(G(nr) + 0x134);
                int n;
                lock (_wellen)
                {
                    _wellen.TryGetValue(gid, out n);
                    _wellen[gid] = n + 1;
                }
                Wellen++;
                var e = Fuer(nr);
                int wa = e != null && e.Wachstum > 0 ? e.Wachstum : _wachstum.Value;
                if (wa <= 0 || n == 0) return vanilla;
                double f = Math.Pow(1 + wa / 100.0, n);
                return (int)Math.Min(500, Math.Round(vanilla * f));
            }
            catch { return vanilla; }
        }

        // H2: Verteidigerzahl und -takt (Simulationstakt)
        private static void Takt(int takt)
        {
            if (_ladung != null || takt < _letzterTakt)
            {
                lock (_wellen)
                {
                    _wellen.Clear();
                    if (_ladung != null) foreach (var kv in _ladung) _wellen[kv.Key] = kv.Value;
                    _ladung = null;
                }
                try { _karte = global::GameData.Instance?.currentMapName ?? ""; } catch { }
            }
            _letzterTakt = takt;
            if (takt % 400 == 3) Lesen();
            if (takt % 20 != 7 || (_vZahl.Value <= 0 && _vTakt.Value <= 0 && _eintraege.Count == 0 && _gespeichert.Count == 0)) return;
            try
            {
                int anzahl = Math.Min(*(int*)(_b + 0x64CCBB0 + 0x50), 20000);
                for (int i = 1; i < anzahl; i++)
                {
                    byte* g = G(i);
                    int typ = *(short*)(g + 0x12E);
                    if (*(short*)(g + 0x12C) == 0 || (typ != 106 && typ != 107 && typ != 2)) continue;
                    var e = Fuer(i);
                    int zahl = e != null && e.Zahl > 0 ? e.Zahl : _vZahl.Value, tk = e != null && e.Takt > 0 ? e.Takt : _vTakt.Value;
                    if (zahl > 0 && *(sbyte*)(g + 0x303) > 0 && *(sbyte*)(g + 0x303) != zahl) *(sbyte*)(g + 0x303) = (sbyte)Math.Min(8, zahl);
                    if (tk > 0 && *(short*)(g + 0x2F6) > tk) *(short*)(g + 0x2F6) = (short)tk;
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_outpost_control] " + ex); }
            }
        }
    }
}
