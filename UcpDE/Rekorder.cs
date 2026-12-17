// o_recorder – Gefechte (Einzelspieler) aufzeichnen und wieder abspielen.
// Idee wie das UCP3-Modul „recorder“ (GPL, nur die Beschreibung gelesen); eigene Umsetzung aus dem DE-Spielcode:
//   Jeder Spielerbefehl geht auch im Einzelspieler durch die Befehlswarteschlange („Chores“) des Mehrspielers: 0x23990 trägt ihn in einen von
//   500 Plätzen ein (Verwalter 0x8574320, Platz i = +0xB0BF8 + i·0x500: Takt, Spieler +4, Art +8, belegt +9, Nummer +0xC, Daten +0x11), 0x1F7E0
//   führt vor jedem Simulationstakt alle fälligen aus. Der Rest der Simulation hängt nur an Karte, Lobby und Startwert.
//   0x1F882 (vor der Ausführung)  → Aufnahme: Befehl mit Takt in die Datei.
//   0x1F7E9 (vor dem Einsammeln)  → Prüfsumme alle n Takte; Wiedergabe: aufgezeichnete Befehle des Takts in freie Plätze legen.
//   0x239B4 (beim Einreihen)      → Wiedergabe: Befehle des zuschauenden Spielers verwerfen (Lobby-/Netzbefehle bleiben).
//   0x95146 (Laden, Aufruf 0x8690) → Zufall des Kartenaufbaus: das Spiel nimmt im Gefecht die Uhrzeit (bestimmt u. a. die Burgen der KI).
//   0xCE0A6 (Byte-Eingriff)       → im Gefecht zählt der 200er-Zähler der Wegebereiche (0xE49D0) nur noch je Takt, nicht je Bild. Sonst hinge der
//                                   Neuaufbau davon ab, wie lange pausiert wurde (im Mehrspieler macht das Spiel es selbst so).
// Start: Lobby = RestartSkirmishMapInfo.encode() (wie „Neu starten“ im Spielmenü), Startwert = EngineInterface.SetMPRandSeed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using UnityEngine;

namespace UcpDE
{
    internal static unsafe class Rekorder
    {
        // Zähler und Zustand (auch für die Abnahme per Reflexion)
        internal static int Aufgenommen, Eingespielt, Gesperrt, Pruefsummen, Abweichungen, ErsteAbweichung = -1, TestAuslassen, Gesamt;
        internal static string Datei = "";
        internal static string Zustand { get { switch (_zustand) { case 1: return "aufnahme"; case 2: return "wiedergabe"; case 3: return "fertig"; default: return "aus"; } } }

        internal const string Ordnername = "Recordings", Endung = ".shcrec";
        private const string Kennung = "SHCREK1";
        private const int VerwalterRva = 0x8574320, TaktRva = 0x3665F58, ZufallRva = 0x856A6D0, FreierPlatzRva = 0x20950;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ZeigerFn(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SperrFn(int art);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void LadeFn();
        private static ZeigerFn _takt, _befehl, _platz, _zufallAufbau;
        private static LadeFn _lade;
        private static SperrFn _sperreFn;
        private static byte* _b;

        private static readonly object _sperre = new object();
        private static volatile int _zustand;          // 0 aus, 1 Aufnahme, 2 Wiedergabe, 3 Wiedergabe zu Ende
        private static bool _erster, _imStart, _fehler, _scharf;
        private static int _letzter, _letzteSumme, _endTakt, _naechster, _ladeStartwert;
        private static BinaryWriter _aus;
        private static Aufzeichnung _geladen, _laeuft;
        private static ConfigEntry<bool> _aufnehmen;
        private static ConfigEntry<int> _hoechstens, _abstand;
        private static ConfigEntry<string> _wiedergabe;
        private static Func<string> _funktionen;
        private static string _meldung = "";
        private static long _meldungBis;

        private sealed class Befehl { internal int Takt, Spieler; internal byte Art; internal int Nummer; internal byte[] Daten; }
        private sealed class Aufzeichnung
        {
            internal string Name = "", Karte = "", Umgebung = ""; internal int Startwert, LadeStartwert; internal bool Zuschauer; internal byte[] Lobby;
            internal readonly List<Befehl> Befehle = new List<Befehl>();
            internal readonly Dictionary<int, uint[]> Summen = new Dictionary<int, uint[]>();
            internal int Ende;
        }

        // Befehlsarten, deren Handler den Ausführungstakt auf 0 setzt (sofort, nur Lobby/Netz/Spielstandabgleich) – nie sperren, nie aufzeichnen.
        // Dazu 0x27/0x28 (Mehrspieler-Spielstand schreiben/laden).
        private static readonly HashSet<int> Netz = new HashSet<int> {
            0x00, 0x01, 0x02, 0x04, 0x05, 0x06, 0x07, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x27, 0x28, 0x2E, 0x2F, 0x30, 0x31, 0x33, 0x34, 0x35, 0x37, 0x38, 0x39, 0x3A, 0x3B,
            0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x50, 0x51, 0x52, 0x54, 0x55, 0x57, 0x58, 0x59, 0x5A, 0x5C, 0x5D, 0x5F, 0x60, 0x62, 0x63, 0x64, 0x65, 0x6E,
            0x70, 0x72, 0x73, 0x76, 0x78 };

        // ------------------------------------------------------------ Start

        // Awake (Unity-Thread)
        internal static void Vorbereiten(ConfigFile cfg, Func<string> funktionen)
        {
            _funktionen = funktionen;
            _aufnehmen = cfg.Bind("Recorder", "Record", true, "o_recorder: record every single-player skirmish (folder Saves/" + Ordnername + ").");
            _hoechstens = cfg.Bind("Recorder", "MaxRecordings", 20, new ConfigDescription("o_recorder: how many recordings to keep; the oldest are deleted (renamed files are always kept).", new AcceptableValueRange<int>(1, 500)));
            _abstand = cfg.Bind("Recorder", "ChecksumTicks", 1000, new ConfigDescription("o_recorder: write a checksum of the game state every this many ticks (800 ticks = one month).", new AcceptableValueRange<int>(100, 20000)));
            _wiedergabe = cfg.Bind("Recorder", "Replay", "", "o_recorder: empty = play normally. latest = every started skirmish replays the latest recording, or the name of a file from Saves/" + Ordnername + ". In game: Ctrl+Shift+F9 switches replay of the latest recording on/off for the next skirmish start.");
            var h = new Harmony("xcara.ucpde.rekorder");
            h.Patch(AccessTools.Method(typeof(FRONT_Multiplayer), "StartSkirmishGame"), prefix: new HarmonyMethod(typeof(Rekorder), nameof(StartVor)), finalizer: new HarmonyMethod(typeof(Rekorder), nameof(StartNach)));
            h.Patch(AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.SetMPRandSeed)), prefix: new HarmonyMethod(typeof(Rekorder), nameof(Startwert)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.stopGameSim)), prefix: new HarmonyMethod(typeof(Rekorder), nameof(SpielEnde)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), "Update"), postfix: new HarmonyMethod(typeof(Rekorder), nameof(Bild)));
        }

        // Spielkern geladen, Hooks gesetzt
        internal static void Starten(IntPtr basis, long taktZelle, long befehlZelle, long sperrZelle, long ladeZelle)
        {
            _b = (byte*)basis;
            _platz = (ZeigerFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + FreierPlatzRva), typeof(ZeigerFn));
            _zufallAufbau = (ZeigerFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x8600), typeof(ZeigerFn));
            _lade = Laden;
            *(long*)ladeZelle = Marshal.GetFunctionPointerForDelegate(_lade).ToInt64();
            _takt = VorTakt; _befehl = Ausgefuehrt; _sperreFn = Sperren;
            *(long*)befehlZelle = Marshal.GetFunctionPointerForDelegate(_befehl).ToInt64();
            *(long*)sperrZelle = Marshal.GetFunctionPointerForDelegate(_sperreFn).ToInt64();
            *(long*)taktZelle = Marshal.GetFunctionPointerForDelegate(_takt).ToInt64();
            Plugin.Log.LogInfo("[o_recorder] ready, folder " + Ordner + (string.IsNullOrEmpty(_wiedergabe.Value.Trim()) ? "" : "; replay: " + _wiedergabe.Value) + ".");
        }

        private static string Ordner => Path.Combine(ConfigSettings.GetSavesPath(), Ordnername);
        private static void Fehler(Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_recorder] " + e); } }
        private static void Melden(string text, int sekunden) { _meldung = text; _meldungBis = Environment.TickCount + sekunden * 1000L; Plugin.Log.LogInfo("[o_recorder] " + text); }

        // ------------------------------------------------------------ Gefechtsstart (Unity-Thread, Simulation steht)

        private static void StartVor(FRONT_Multiplayer __instance, ref HUD_IngameMenu.RestartSkirmishMapInfo customTrailRestartInfo)
        {
            _imStart = false; _geladen = null;
            try
            {
                Schluss("new skirmish");
                if (_b == null || FRONT_Multiplayer.coopGame) return;
                _ladeStartwert = Uhr();
                _imStart = true;
                string datei = WiedergabeDatei();
                if (datei == null) return;
                var a = Lesen(datei);
                var info = HUD_IngameMenu.RestartSkirmishMapInfo.decode(a.Lobby);
                if (info?.selectedHeader == null) { Melden(Sprache.T("Replay not possible: map „", "Wiedergabe nicht möglich: Karte „") + a.Karte + Sprache.T("“ not found.", "“ nicht gefunden."), 30); return; }
                // wie FRONT_Multiplayer.RestartSkirmishGame, nur ohne dessen eigenen Startaufruf
                var t = Traverse.Create(__instance);
                __instance.currentLobby = new Platform_Multiplayer.MPLobby(info);
                __instance.PopulateAIVsFromRestartInfo(info);
                Platform_Multiplayer.Instance.activeLobby = __instance.currentLobby;
                t.Field("MPsetupData").SetValue(info.MPsetupData);
                t.Field("selectedMPHeader").SetValue(info.selectedHeader);
                __instance.trailMakerMode = info.customTestMission;
                __instance.extremeTrailCustomised = info.customisedExtremeTrail;
                var ids = t.Method("updateSteamIDMappings");
                ids.GetValue();
                if (__instance.currentLobby.kickEmptySlots()) ids.GetValue();
                FRONT_Multiplayer.spectatorMode = a.Zuschauer;
                customTrailRestartInfo = info.customTrail ? info : null;
                _geladen = a; _ladeStartwert = a.LadeStartwert; _scharf = false;
            }
            catch (Exception e) { Melden(Sprache.T("Replay not possible: ", "Wiedergabe nicht möglich: ") + e.Message, 30); Plugin.Log.LogError("[o_recorder] " + e); }
        }

        private static int Uhr() => (int)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

        // anstelle von 0x8690 (Startwert = Uhrzeit, Tabelle aufbauen) beim Laden einer Gefechtskarte, kann mehrmals je Start kommen
        private static void Laden()
        {
            try
            {
                byte* obj = _b + ZufallRva;
                *(int*)(obj + 4) = _imStart ? _ladeStartwert : Uhr();
                _zufallAufbau(new IntPtr(obj));
            }
            catch (Exception e) { Fehler(e); }
        }

        private static void StartNach() { _imStart = false; }

        // SetMPRandSeed im Gefechtsstart = letzte Stelle vor dem Simulationsstart, Lobby und Startwert stehen fest
        private static void Startwert(ref int seed)
        {
            if (!_imStart) return;
            _imStart = false;
            try
            {
                lock (_sperre)
                {
                    Aufgenommen = Eingespielt = Gesperrt = Pruefsummen = Abweichungen = Gesamt = 0; ErsteAbweichung = -1;
                    _erster = true; _letzteSumme = -1; _naechster = 0;
                    if (_geladen != null)
                    {
                        _laeuft = _geladen; _geladen = null;
                        seed = _laeuft.Startwert; Datei = _laeuft.Name; Gesamt = _laeuft.Befehle.Count; _endTakt = _laeuft.Ende;
                        UmgebungPruefen(_laeuft.Umgebung);
                        _zustand = 2;
                        Melden(Sprache.T("Replay ", "Wiedergabe ") + _laeuft.Name + ": " + Gesamt + Sprache.T(" commands, ", " Befehle, ") + _laeuft.Summen.Count + Sprache.T(" checksums, until tick ", " Prüfsummen, bis Takt ") + _endTakt + Sprache.T(", seed ", ", Startwert ") + seed + ".", 10);
                    }
                    else if (_aufnehmen.Value) AufnahmeBeginnen(seed);
                }
            }
            catch (Exception e) { _zustand = 0; Plugin.Log.LogError("[o_recorder] " + e); }
        }

        private static void AufnahmeBeginnen(int seed)
        {
            var info = MainViewModel.Instance.HUDIngameMenu.restartSkirmishMapInfo;
            if (info?.selectedHeader == null) return;
            byte[] lobby = info.encode();
            Directory.CreateDirectory(Ordner);
            Aufraeumen();
            string karte = info.selectedHeader.display_filename ?? info.selectedHeader.fileName ?? "Karte";
            var sb = new StringBuilder();
            foreach (char c in karte) sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            string pfad = Path.Combine(Ordner, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + sb + Endung);
            _aus = new BinaryWriter(new FileStream(pfad, FileMode.Create, FileAccess.Write, FileShare.Read), Encoding.UTF8);
            _aus.Write(Kennung); _aus.Write(2);
            _aus.Write(karte); _aus.Write(seed); _aus.Write(_ladeStartwert); _aus.Write(FRONT_Multiplayer.spectatorMode);
            _aus.Write(lobby.Length); _aus.Write(lobby);
            _aus.Write(Umgebung());
            _aus.Flush();
            Datei = Path.GetFileName(pfad);
            _zustand = 1;
            Plugin.Log.LogInfo("[o_recorder] recording starts: " + pfad + " (seed " + seed + ").");
        }

        // nur eigene, nicht umbenannte Dateien (JJJJMMTT_hhmmss_…)
        private static void Aufraeumen()
        {
            var l = new List<string>();
            foreach (string f in Directory.GetFiles(Ordner, "*" + Endung))
                if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), "^[0-9]{8}_[0-9]{6}_") && f.IndexOf("sharai", StringComparison.OrdinalIgnoreCase) < 0) l.Add(f);
            l.Sort(StringComparer.Ordinal);
            for (int i = 0; i < l.Count - (_hoechstens.Value - 1); i++)
                try { File.Delete(l[i]); Plugin.Log.LogInfo("[o_recorder] old recording deleted: " + Path.GetFileName(l[i])); } catch { }
        }

        private static string WiedergabeDatei()
        {
            string w = _scharf ? "latest" : (_wiedergabe.Value ?? "").Trim();
            if (w.Length == 0) return null;
            if (!w.Equals("latest", StringComparison.OrdinalIgnoreCase))
            {
                string p = Path.Combine(Ordner, w.EndsWith(Endung, StringComparison.OrdinalIgnoreCase) ? w : w + Endung);
                if (File.Exists(p)) return p;
                Melden(Sprache.T("Recording not found: ", "Aufzeichnung nicht gefunden: ") + p, 30);
                return null;
            }
            string best = Juengste();
            if (best == null) Melden(Sprache.T("No recording available – normal game.", "Keine Aufzeichnung vorhanden – normales Spiel."), 15);
            return best;
        }

        private static string Juengste()
        {
            if (!Directory.Exists(Ordner)) return null;
            string best = null; DateTime zeit = DateTime.MinValue;
            foreach (string f in Directory.GetFiles(Ordner, "*" + Endung)) { var z = File.GetLastWriteTimeUtc(f); if (z > zeit) { zeit = z; best = f; } }
            return best;
        }

        // ------------------------------------------------------------ Datei

        private static Aufzeichnung Lesen(string pfad)
        {
            var a = new Aufzeichnung { Name = Path.GetFileName(pfad) };
            using (var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(pfad)), Encoding.UTF8))
            {
                if (r.ReadString() != Kennung || r.ReadInt32() != 2) throw new InvalidDataException("unknown or old file format: " + a.Name);
                a.Karte = r.ReadString(); a.Startwert = r.ReadInt32(); a.LadeStartwert = r.ReadInt32(); a.Zuschauer = r.ReadBoolean();
                a.Lobby = r.ReadBytes(r.ReadInt32());
                a.Umgebung = r.ReadString();
                try   // nach einem Absturz kann der letzte Satz abgeschnitten sein
                {
                    while (r.BaseStream.Position < r.BaseStream.Length)
                    {
                        byte art = r.ReadByte(); int takt = r.ReadInt32();
                        if (art == 1)
                        {
                            var c = new Befehl { Takt = takt, Spieler = r.ReadInt32(), Art = r.ReadByte(), Nummer = r.ReadInt32() };
                            int n = r.ReadUInt16(); c.Daten = r.ReadBytes(n);
                            if (n > 0x4EC || c.Daten.Length < n) break;
                            a.Befehle.Add(c);
                        }
                        else if (art == 2) a.Summen[takt] = new[] { r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32() };
                        else if (art != 3) throw new InvalidDataException("file corrupted: " + a.Name);
                        if (takt > a.Ende) a.Ende = takt;
                    }
                }
                catch (EndOfStreamException) { }
            }
            return a;
        }

        // Spiel-/Modstand, mit dem die Aufnahme entstand: eine Zeile je Plugin bzw. UcpDE-Funktion
        private static string Umgebung()
        {
            var l = new List<string>();
            foreach (var p in BepInEx.Bootstrap.Chainloader.PluginInfos.Values) l.Add("Plugin " + p.Metadata.GUID + " " + p.Metadata.Version);
            foreach (string f in (_funktionen?.Invoke() ?? "").Split(',')) if (f.Length > 0) l.Add("UcpDE " + f);
            l.Sort(StringComparer.Ordinal);
            return string.Join("\n", l);
        }

        private static void UmgebungPruefen(string damals)
        {
            var alt = new HashSet<string>(damals.Split('\n')); var neu = new HashSet<string>(Umgebung().Split('\n'));
            var diff = new List<string>();
            foreach (string s in alt) if (!neu.Contains(s)) diff.Add("-" + s);
            foreach (string s in neu) if (!alt.Contains(s)) diff.Add("+" + s);
            if (diff.Count > 0) Plugin.Log.LogWarning("[o_recorder] game or mod state differs from the recording (- then, + now): " + string.Join("; ", diff));
        }

        // ------------------------------------------------------------ Rückrufe aus dem Spielkern (Spielthread)

        private static void VorTakt(IntPtr verwalter)
        {
            if (_zustand != 1 && _zustand != 2) return;
            try
            {
                lock (_sperre)
                {
                    int t = *(int*)(_b + TaktRva);
                    if (!_erster && t != _letzter && t != _letzter + 1) { Schluss("tick jumps from " + _letzter + " to " + t); return; }
                    _erster = false; _letzter = t;
                    if (_zustand == 1)
                    {
                        if (t > 0 && t % _abstand.Value == 0 && t != _letzteSumme)
                        {
                            _letzteSumme = t; Pruefsummen++;
                            _aus.Write((byte)2); _aus.Write(t);
                            foreach (uint u in Pruefsumme()) _aus.Write(u);
                            _aus.Flush();
                        }
                        return;
                    }
                    if (_zustand != 2) return;
                    if (t != _letzteSumme && _laeuft.Summen.TryGetValue(t, out uint[] soll)) { _letzteSumme = t; Vergleichen(t, soll); }
                    while (_naechster < _laeuft.Befehle.Count && _laeuft.Befehle[_naechster].Takt <= t) Einspielen(_laeuft.Befehle[_naechster++], t, (byte*)verwalter);
                    if (t >= _endTakt && _naechster >= _laeuft.Befehle.Count)
                    {
                        _zustand = 3;
                        Melden(Sprache.T("Replay finished (tick ", "Wiedergabe zu Ende (Takt ") + t + "): " + Eingespielt + "/" + Gesamt + Sprache.T(" commands, ", " Befehle, ") + Pruefsummen + Sprache.T(" checksums, ", " Prüfsummen, ") +
                               (Abweichungen == 0 ? Sprache.T("no deviation", "keine Abweichung") : Abweichungen + Sprache.T(" deviations from tick ", " Abweichungen ab Takt ") + ErsteAbweichung) + Sprache.T(". Input free again.", ". Eingaben wieder frei."), 20);
                    }
                }
            }
            catch (Exception e) { Fehler(e); }
        }

        // eintrag = Platz in der Befehlswarteschlange, wird gleich ausgeführt
        private static void Ausgefuehrt(IntPtr eintrag)
        {
            if (_zustand != 1) return;
            try
            {
                lock (_sperre)
                {
                    if (_aus == null) return;
                    byte* e = (byte*)eintrag;
                    if (Netz.Contains(e[8])) return;
                    int n = 0x4EC;
                    while (n > 0 && e[0x11 + n - 1] == 0) n--;
                    _aus.Write((byte)1); _aus.Write(*(int*)(_b + TaktRva)); _aus.Write(*(int*)(e + 4)); _aus.Write(e[8]); _aus.Write(*(int*)(e + 0xC)); _aus.Write((ushort)n);
                    for (int i = 0; i < n; i++) _aus.Write(e[0x11 + i]);
                    Aufgenommen++;
                }
            }
            catch (Exception e) { Fehler(e); }
        }

        // 1 = Befehl nicht einreihen
        private static int Sperren(int art)
        {
            if (_zustand != 2 || Netz.Contains(art & 0xFF)) return 0;
            Gesperrt++;
            return 1;
        }

        private static void Einspielen(Befehl c, int t, byte* v)
        {
            if (TestAuslassen > 0) { TestAuslassen--; return; }   // nur Abnahme (Gegenprobe)
            if (c.Takt < t) Plugin.Log.LogWarning("[o_recorder] command " + c.Art.ToString("X") + " from tick " + c.Takt + " only at tick " + t + ".");
            _platz(new IntPtr(v));                                // 0x20950: nächster freier Platz → +0x84CC8
            byte* e = v + 0xB0BF8 + (long)*(int*)(v + 0x84CC8) * 0x500;
            for (int i = 0; i < 0x500; i += 8) *(long*)(e + i) = 0;
            *(int*)e = t; *(int*)(e + 4) = c.Spieler; e[8] = c.Art; *(int*)(e + 0xC) = c.Nummer;
            for (int i = 0; i < c.Daten.Length; i++) e[0x11 + i] = c.Daten[i];
            e[9] = 1;
            Eingespielt++;
        }

        // ------------------------------------------------------------ Prüfsumme

        private static readonly string[] Teile = { "random", "units", "buildings", "goods/gold/taxes" };

        private static uint Misch(uint h, int w) { unchecked { return (h ^ (uint)w) * 16777619u; } }

        private static uint[] Pruefsumme()
        {
            uint zufall = (uint)*(int*)(_b + ZufallRva + 0x9C48), ein = 2166136261, geb = 2166136261, war = 2166136261;
            zufall = Misch(Misch(2166136261, (int)zufall), *(int*)(_b + ZufallRva + 4));
            int n = Math.Min(*(int*)(_b + 0x67E8400), 10000);
            for (int i = 1; i <= n; i++)
            {
                byte* u = _b + 0x67E8400 + (long)i * 0x490;
                if (*(short*)(u + 0x6E4) != 2) continue;
                ein = Misch(ein, i); ein = Misch(ein, *(short*)(u + 0x6E6)); ein = Misch(ein, *(short*)(u + 0x6EE)); ein = Misch(ein, *(int*)(u + 0x71C));
                ein = Misch(ein, *(int*)(u + 0x744)); ein = Misch(ein, *(int*)(u + 0xA20));
            }
            n = Math.Min(*(int*)(_b + 0x64CCBB0 + 0x50), 4000);
            for (int i = 1; i <= n; i++)
            {
                byte* g = _b + 0x64CCBB0 + (long)i * 0x32C;
                if (*(short*)(g + 0x12C) == 0) continue;
                geb = Misch(geb, i); geb = Misch(geb, *(int*)(g + 0x12C)); geb = Misch(geb, *(short*)(g + 0x132)); geb = Misch(geb, *(int*)(g + 0x14A)); geb = Misch(geb, *(int*)(g + 0x168));
            }
            for (int p = 1; p <= 8; p++)
            {
                byte* pb = _b + 0x379ADD0 + (long)p * 0x583C;
                for (int w = 1; w < 25; w++) war = Misch(war, *(int*)(pb + 0x4D0 + w * 4));
                war = Misch(war, *(int*)(pb + 0x2188)); war = Misch(war, *(int*)(pb + 0x218C));   // Steuer- und Rationsstufe
            }
            return new[] { zufall, ein, geb, war };
        }

        private static void Vergleichen(int t, uint[] soll)
        {
            uint[] ist = Pruefsumme();
            Pruefsummen++;
            var teile = new List<string>();
            for (int i = 0; i < 4; i++) if (ist[i] != soll[i]) teile.Add(Teile[i]);
            if (teile.Count == 0) return;
            Abweichungen++;
            if (ErsteAbweichung >= 0) return;
            ErsteAbweichung = t;
            Plugin.Log.LogError("[o_recorder] replay differs from the recording from tick " + t + ": " + string.Join(", ", teile) + ".");
        }

        // ------------------------------------------------------------ Ende, Anzeige

        private static void SpielEnde() { try { Schluss("skirmish left"); } catch (Exception e) { Fehler(e); } }

        private static void Schluss(string grund)
        {
            lock (_sperre)
            {
                int z = _zustand;
                _zustand = 0;
                if (z == 1 && _aus != null)
                {
                    _aus.Write((byte)3); _aus.Write(_letzter);
                    _aus.Dispose(); _aus = null;
                    Plugin.Log.LogInfo("[o_recorder] recording ended (" + grund + "): " + Datei + ", " + Aufgenommen + " commands, " + Pruefsummen + " checksums, last tick " + _letzter + ".");
                }
                else if (z == 2) Plugin.Log.LogInfo("[o_recorder] replay aborted (" + grund + ") at tick " + _letzter + ", deviations " + Abweichungen + ".");
                _laeuft = null;
            }
        }

        private static GameObject _objekt;

        private static void Bild()
        {
            try
            {
                if (EditorAnzeige.Taste(KeyCode.F9))
                {
                    _scharf = !_scharf && Juengste() != null;
                    Melden(_scharf ? Sprache.T("The next skirmish start replays: ", "Der nächste Gefechtsstart spielt ab: ") + Path.GetFileName(Juengste()) : Sprache.T("Replay off (or no recording available).", "Wiedergabe aus (oder keine Aufzeichnung vorhanden)."), 8);
                }
                if (_objekt != null) return;
                _objekt = new GameObject("UcpDE.Rekorder") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(_objekt);
                _objekt.AddComponent<Anzeige>();
            }
            catch (Exception e) { Fehler(e); }
        }

        private sealed class Anzeige : MonoBehaviour
        {
            private GUIStyle _stil;
            private void OnGUI()
            {
                if (Event.current.type != EventType.Repaint) return;
                string text = _zustand == 2 ? Sprache.T("Replay  tick ", "Wiedergabe  Takt ") + _letzter + " / " + _endTakt + (ErsteAbweichung >= 0 ? Sprache.T("   (differs since tick ", "   (weicht ab seit Takt ") + ErsteAbweichung + ")" : "") : "";
                if (_meldung.Length > 0)
                {
                    if (Environment.TickCount < _meldungBis) text = text.Length > 0 ? text + "\n" + _meldung : _meldung;
                    else _meldung = "";
                }
                if (text.Length == 0) return;
                if (_stil == null) _stil = new GUIStyle(GUI.skin.label) { wordWrap = false };
                _stil.fontSize = Math.Max(12, Screen.height / 60);
                _stil.normal.textColor = new Color(1f, 0.95f, 0.8f);
                var inhalt = new GUIContent(text);
                Vector2 g = _stil.CalcSize(inhalt);
                var feld = new Rect((Screen.width - g.x) / 2f - 6, Screen.height * 0.06f, g.x + 12, g.y + 8);
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(feld, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(feld.x + 6, feld.y + 4, g.x, g.y), inhalt, _stil);
            }
        }
    }
}
