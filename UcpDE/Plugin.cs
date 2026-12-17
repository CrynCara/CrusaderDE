// UcpDE – Funktionen des Unofficial Crusader Patch (UCP 2.15 / UCP3 ucp2-legacy) für Stronghold Crusader DE 2.8.
//
// Jede Funktion besteht aus Byte-Eingriffen in den nativen Kern CrusaderDE.dll (RVA relativ zum Modul).
// Liste: patches.json neben der DLL. Je Eingriff: rva (hex), orig (erwartete Originalbytes, hex), neu (hex).
// Sicherheit: geschrieben wird nur, wenn ALLE Originalbytes einer Funktion übereinstimmen (sonst Warnung, nichts geändert).
// Code-Höhlen ("hooks"): an rva werden die Originalbytes (mind. 5, positionsunabhängig) durch JMP auf eine Höhle nahe dem
// Modul ersetzt; die Höhle führt "code" aus, dann die Originalbytes, dann JMP zurück hinter die Stelle.
// Ein-/Ausschalten je Funktion: BepInEx\config\xcara.ucpde.cfg (Standard laut patches.json).
// Der Kern wird von Unity erst beim ersten Aufruf geladen → das Plugin wartet, bis CrusaderDE.dll im Prozess ist.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace UcpDE
{
    [BepInPlugin("xcara.ucpde", "UcpDE", "0.23.2")]
    [BepInDependency("APIShared_Serp", "0.84.1")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        private readonly List<Funktion> _funktionen = new List<Funktion>();
        private bool _fertig;

        private class Eingriff { public long Rva; public byte[] Orig, Neu; }
        // CodeText: Hex-Bytes; "@RVA" = rel32 auf eine Modulstelle (bezogen auf das Ende der 4 Bytes);
        // "%NAME" = rel32 auf einen eigenen, mit 0 vorbelegten Datenblock (64 Byte am Ende der Höhle, je Name einmal, für RIP-relative Zugriffe).
        // Enthält der Code solche Sprungziele, springt er selbst zurück: dann werden weder Originalbytes noch Rücksprung angehängt.
        private class Hook { public long Rva; public byte[] Orig; public string CodeText; }

        private class Funktion
        {
            public string Name, Beschreibung;
            public bool Standard;
            public ConfigEntry<bool> An;
            public readonly List<Eingriff> Eingriffe = new List<Eingriff>();
            public readonly List<Hook> Hooks = new List<Hook>();
            // 0.6.0: Spielwerte über den Script Extender (GameGlobalsManager, ManagedValue.Push) statt Bytes –
            // für Stellen, die SE/APIShared selbst übernommen haben (z. B. Beliebtheit).
            public readonly Dictionary<string, int> SeWerte = new Dictionary<string, int>();
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr adr, UIntPtr size, uint neu, out uint alt);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr adr, UIntPtr size, uint typ, uint schutz);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr prozess, IntPtr adr, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private IntPtr _hoehle;
        private int _hoehleBelegt;
        private int _datenAnfang = HoehleGroesse;   // Datenblöcke von oben nach unten
        private readonly Dictionary<string, long> _daten = new Dictionary<string, long>();

        private long Datenblock(string name)
        {
            if (_daten.TryGetValue(name, out long a))
                return a;
            _datenAnfang -= 64;
            a = _hoehle.ToInt64() + _datenAnfang;
            Marshal.Copy(new byte[64], 0, new IntPtr(a), 64);
            _daten[name] = a;
            Log.LogInfo($"Data block {name} at 0x{a:X}");
            return a;
        }
        private const int HoehleGroesse = 0x10000;

        private void Awake()
        {
            Log = Logger;
            string pfad = Path.Combine(Path.GetDirectoryName(Info.Location), "patches.json");
            if (!File.Exists(pfad))
            {
                Log.LogError("patches.json missing: " + pfad);
                _fertig = true;
                return;
            }
            Lesen(File.ReadAllText(pfad));
            try { Namen.Umwandeln(Config); } catch (Exception e) { Log.LogError("Converting the old settings failed: " + e); }
            foreach (var f in _funktionen)
                f.An = Config.Bind("Functions", f.Name, f.Standard, f.Beschreibung);
            OhneApiAussortieren();
            Log.LogInfo($"UcpDE: {_funktionen.Count} functions loaded, waiting for CrusaderDE.dll ...");
            // 0.11.0: APIShared-Schnittstellen statt eigener Bytes (Anmeldung auf dem Unity-Thread vor der ersten Mission)
            KiTaktik.Vorbereiten(Config);
            var tun = _funktionen.Find(x => x.Name == "ai_raid_tunnelers");
            if (tun != null && tun.An.Value)
                try { ApiBausteine.TunnelgraeberRaub(() => tun.An.Value); } catch (Exception e) { Log.LogError("[ai_raid_tunnelers] " + e); }
            var huhn = _funktionen.Find(x => x.Name == "c_no_chicken");
            if (huhn != null && huhn.An.Value)
                try { ApiBausteine.KeineHuehner(true); } catch (Exception e) { Log.LogError("[c_no_chicken] " + e); }
            if ((_funktionen.Find(x => x.Name == "o_wall_over_workers")?.An.Value ?? false) || (_funktionen.Find(x => x.Name == "o_doors_relocate")?.An.Value ?? false))
                try { if (ApiDa(Umsetzen)) MauerArbeiter.Vorbereiten(); } catch (Exception e) { Log.LogError("[o_wall_over_workers] " + e); }
            if (ApiDa("APIShared.NativeSites.NativeSiteRegistry, APIShared"))
                try { ApiBausteine.AufrufeAnmelden(); } catch (Exception e) { Log.LogWarning("CallOnly registration: " + e.Message); }
            // 0.14.0: Reparatur-Knopf für alle Gebäude (APIShared BuildingPanelSections, Unity-Thread)
            if (_funktionen.Find(x => x.Name == "o_repair_all_buildings")?.An.Value ?? false)
                try { Reparatur.Anmelden(Config); } catch (Exception e) { Log.LogError("[o_repair_all_buildings] " + e); }
            if (_funktionen.Find(x => x.Name == "o_ally_deliveries")?.An.Value ?? false)
                try { Verbuendete.Anmelden(Config); } catch (Exception e) { Log.LogError("[o_ally_deliveries] " + e); }
            if (_funktionen.Find(x => x.Name == "o_outpost_control")?.An.Value ?? false)
                try { Aussenposten.Anmelden(); } catch (Exception e) { Log.LogError("[o_outpost_control] " + e); }
            if (_funktionen.Find(x => x.Name == "ai_towerengines")?.An.Value ?? false)
                try { Turmgeraete.Anmelden(); } catch (Exception e) { Log.LogError("[ai_towerengines] " + e); }
            if (_funktionen.Find(x => x.Name == "o_trail_missions")?.An.Value ?? false)
                try { Kreuzzug.Vorbereiten(); } catch (Exception e) { Log.LogError("[o_trail_missions] " + e); }
            if (_funktionen.Find(x => x.Name == "o_recruit_stance")?.An.Value ?? false)
                try { Rekruten.KnopfAnmelden(); } catch (Exception e) { Log.LogError("[o_recruit_stance] " + e); }
            if (_funktionen.Find(x => x.Name == "o_rally_buttons")?.An.Value ?? false)
                try { Sammelpunkt.Anmelden(); } catch (Exception e) { Log.LogError("[o_rally_buttons] " + e); }
            if (_funktionen.Find(x => x.Name == "o_shfy_resourcequantity")?.An.Value ?? false)
                try { ApiBausteine.LiefermengeStronghold(); } catch (Exception e) { Log.LogError("[o_shfy_resourcequantity] " + e); }
            if (_funktionen.Find(x => x.Name == "o_smooth_zoom")?.An.Value ?? false)
                try { Zoom.Starten(Config); } catch (Exception e) { Log.LogError("[o_smooth_zoom] " + e); }
            if (_funktionen.Find(x => x.Name == "o_gatehouse_centred")?.An.Value ?? false)
                try { Torwege.MitteStarten(); } catch (Exception e) { Log.LogError("[o_gatehouse_centred] " + e); }
            if (_funktionen.Find(x => x.Name == "o_shop_autoclick")?.An.Value ?? false)
                try { Dauerklick.Starten(Config); } catch (Exception e) { Log.LogError("[o_shop_autoclick] " + e); }
            if (_funktionen.Find(x => x.Name == "o_editor_tools")?.An.Value ?? false)
                try { Editorwerkzeuge.Starten(Config); } catch (Exception e) { Log.LogError("[o_editor_tools] " + e); }
            if (_funktionen.Find(x => x.Name == "o_autosave_rotation")?.An.Value ?? false)
                try { Autosave.Starten(Config); } catch (Exception e) { Log.LogError("[o_autosave_rotation] " + e); }
            if (_funktionen.Find(x => x.Name == "o_player_keep_rotation")?.An.Value ?? false)
                try { Bergfried.Starten(Config); } catch (Exception e) { Log.LogError("[o_player_keep_rotation] " + e); }
            if (_funktionen.Find(x => x.Name == "o_editor_counts")?.An.Value ?? false)
                try { EditorZaehler.Starten(Config); } catch (Exception e) { Log.LogError("[o_editor_counts] " + e); }
            if (_funktionen.Find(x => x.Name == "o_editor_plants")?.An.Value ?? false)
                try { EditorPflanzen.Starten(Config); } catch (Exception e) { Log.LogError("[o_editor_plants] " + e); }
            if (_funktionen.Find(x => x.Name == "o_editor_herds")?.An.Value ?? false)
                try { EditorHerden.Vorbereiten(Config); } catch (Exception e) { Log.LogError("[o_editor_herds] " + e); }
            if (_funktionen.Find(x => x.Name == "o_editor_eraser")?.An.Value ?? false)
                try { EditorRadierer.Vorbereiten(Config); } catch (Exception e) { Log.LogError("[o_editor_eraser] " + e); }
            if (_funktionen.Find(x => x.Name == "o_editor_autosave")?.An.Value ?? false)
                try { EditorAutosave.Starten(Config); } catch (Exception e) { Log.LogError("[o_editor_autosave] " + e); }
            if (_funktionen.Find(x => x.Name == "o_tunneler_attack_button")?.An.Value ?? false)
                try { Tunnelknopf.Anmelden(); } catch (Exception e) { Log.LogError("[o_tunneler_attack_button] " + e); }
            if ((_funktionen.Find(x => x.Name == "o_siege_tower_escort_order")?.An.Value ?? false) && (_funktionen.Find(x => x.Name == "o_siege_tower_escort")?.An.Value ?? false))
                try { Turmknopf.Anmelden(); } catch (Exception e) { Log.LogError("[o_siege_tower_escort_order] " + e); }
            if (_funktionen.Find(x => x.Name == "o_recorder")?.An.Value ?? false)
                try { Rekorder.Vorbereiten(Config, () => string.Join(",", _funktionen.FindAll(x => x.An.Value).ConvertAll(x => x.Name))); } catch (Exception e) { Log.LogError("[o_recorder] " + e); }
            if (_funktionen.Find(x => x.Name == "o_save_recyclebin")?.An.Value ?? false)
                try { Papierkorb.Starten(Config); } catch (Exception e) { Log.LogError("[o_save_recyclebin] " + e); }
            if (_funktionen.Find(x => x.Name == "o_map_screenshot")?.An.Value ?? false)
                try { Kartenfoto.Starten(Config); } catch (Exception e) { Log.LogError("[o_map_screenshot] " + e); }
            if (_funktionen.Find(x => x.Name == "o_weather")?.An.Value ?? false)
                try { Wetter.Starten(Config); } catch (Exception e) { Log.LogError("[o_weather] " + e); }
            Starten();
        }

        // 0.22.0: Funktionen, die Schnittstellen aus einem APIShared nach 0.84.1 brauchen. Fehlt die Schnittstelle, bleibt nur diese Funktion aus.
        private const string Umsetzen = "APIShared.Units.UnitRelocationService, APIShared";
        private static readonly Dictionary<string, string> NeueresApi = new Dictionary<string, string>
        {
            { "ai_raid_tunnelers", "APIShared.Units.AiMilitary.AiRaidAdmission, APIShared" },
            { "o_wall_over_workers", Umsetzen },
        };
        internal static bool ApiDa(string typ)
        {
            try { return Type.GetType(typ) != null; } catch { return false; }
        }
        private static bool GildeInApi()
        {
            try
            {
                return Type.GetType("APIShared.Units.AiMilitary.Native.AiRaidAdmissionNative, APIShared")?.GetField("RecruitRva",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetRawConstantValue() is int rva && rva == 0x40BF3;
            }
            catch { return false; }
        }
        internal static bool UmsetzenDa => ApiDa(Umsetzen);

        private void OhneApiAussortieren()
        {
            foreach (var kv in NeueresApi)
                if (_funktionen.RemoveAll(f => f.Name == kv.Key && f.An.Value && !ApiDa(kv.Value)) > 0)
                    Log.LogWarning($"[{kv.Key}] needs a newer APIShared than the installed one - function stays off.");
        }

        // patches.json ohne JSON-Bibliothek lesen (einfaches festes Format, siehe Datei)
        private void Lesen(string text)
        {
            var fRx = new Regex("\\{\\s*\"name\"\\s*:\\s*\"(?<n>[^\"]+)\"\\s*,\\s*\"beschreibung\"\\s*:\\s*\"(?<b>[^\"]*)\"\\s*,\\s*\"standard\"\\s*:\\s*(?<s>true|false)\\s*,\\s*\"eingriffe\"\\s*:\\s*\\[(?<e>[^\\]]*)\\](\\s*,\\s*\"hooks\"\\s*:\\s*\\[(?<h>[^\\]]*)\\])?(\\s*,\\s*\"se_werte\"\\s*:\\s*\\{(?<v>[^}]*)\\})?", RegexOptions.Singleline);
            var vRx = new Regex("\"(?<k>[A-Za-z0-9_]+)\"\\s*:\\s*(?<z>-?[0-9]+)");
            var hRx = new Regex("\\{\\s*\"rva\"\\s*:\\s*\"(?<r>[0-9A-Fa-fx]+)\"\\s*,\\s*\"orig\"\\s*:\\s*\"(?<o>[0-9A-Fa-f ]+)\"\\s*,\\s*\"code\"\\s*:\\s*\"(?<c>[0-9A-Za-z @%_]+)\"\\s*\\}");
            var eRx = new Regex("\\{\\s*\"rva\"\\s*:\\s*\"(?<r>[0-9A-Fa-fx]+)\"\\s*,\\s*\"orig\"\\s*:\\s*\"(?<o>[0-9A-Fa-f ]+)\"\\s*,\\s*\"neu\"\\s*:\\s*\"(?<w>[0-9A-Fa-f ]+)\"\\s*\\}");
            foreach (Match m in fRx.Matches(text))
            {
                var f = new Funktion { Name = m.Groups["n"].Value, Beschreibung = m.Groups["b"].Value, Standard = m.Groups["s"].Value == "true" };
                foreach (Match e in eRx.Matches(m.Groups["e"].Value))
                    f.Eingriffe.Add(new Eingriff { Rva = Convert.ToInt64(e.Groups["r"].Value.Replace("0x", ""), 16), Orig = Hex(e.Groups["o"].Value), Neu = Hex(e.Groups["w"].Value) });
                foreach (Match h in hRx.Matches(m.Groups["h"].Value))
                    f.Hooks.Add(new Hook { Rva = Convert.ToInt64(h.Groups["r"].Value.Replace("0x", ""), 16), Orig = Hex(h.Groups["o"].Value), CodeText = h.Groups["c"].Value });
                foreach (Match v in vRx.Matches(m.Groups["v"].Value))
                    f.SeWerte[v.Groups["k"].Value] = int.Parse(v.Groups["z"].Value);
                _funktionen.Add(f);
            }
        }

        private static byte[] Hex(string s)
        {
            var t = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var b = new byte[t.Length];
            for (int i = 0; i < t.Length; i++)
                b[i] = Convert.ToByte(t[i], 16);
            return b;
        }

        private void Starten()
        {
            if (_fertig)
                return;
            // eigener Hintergrund-Thread: unabhängig davon, ob Unity Update() für dieses Plugin aufruft
            new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 1200 && !_fertig; i++)
                {
                    IntPtr basis = ModulSuchen();
                    if (basis != IntPtr.Zero)
                    {
                        _fertig = true;
                        Log.LogInfo($"CrusaderDE.dll found at 0x{basis.ToInt64():X}");
                        try { Anwenden(basis); } catch (Exception e) { Log.LogError(e.ToString()); }
                        return;
                    }
                    System.Threading.Thread.Sleep(500);
                }
                if (!_fertig)
                    Log.LogError("CrusaderDE.dll not found after 10 minutes - no function applied.");
            }) { IsBackground = true, Name = "UcpDE" }.Start();
        }

        private static IntPtr ModulSuchen()
        {
            IntPtr h = GetModuleHandleW("CrusaderDE.dll");
            if (h != IntPtr.Zero)
                return h;
            try
            {
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase))
                        return m.BaseAddress;
            }
            catch { }
            return IntPtr.Zero;
        }

        private void Anwenden(IntPtr basis)
        {
            int an = 0;
            foreach (var f in _funktionen)
            {
                if (!f.An.Value)
                    continue;
                bool passt = true;
                // 0.23.1: neuere APIShared überspringt einen Tunnelgräber ohne Gilde selbst (gleicher Sprung 0x40CE4); dann entfällt unser Hook.
                if (f.Name == "ai_raid_tunnelers" && f.Hooks.Count > 0 && ApiBausteine.TunnelgraeberAngemeldet && GildeInApi())
                {
                    f.Hooks.Clear();
                    Log.LogInfo("[ai_raid_tunnelers] missing guild is handled by APIShared - own hook not needed.");
                }
                var pruefen = new List<Eingriff>(f.Eingriffe);
                foreach (var h in f.Hooks)
                    pruefen.Add(new Eingriff { Rva = h.Rva, Orig = h.Orig });
                foreach (var e in pruefen)
                {
                    var ist = new byte[e.Orig.Length];
                    Marshal.Copy(new IntPtr(basis.ToInt64() + e.Rva), ist, 0, ist.Length);
                    if (!Gleich(ist, e.Orig))
                    {
                        passt = false;
                        Log.LogWarning($"[{f.Name}] RVA 0x{e.Rva:X}: original bytes do not match (is {BitConverter.ToString(ist)}, expected {BitConverter.ToString(e.Orig)}) - function not applied.");
                        break;
                    }
                }
                if (!passt)
                    continue;
                if (f.SeWerte.Count > 0)
                    lock (_seOffen) foreach (var kv in f.SeWerte) _seOffen.Add((f.Name, kv.Key, kv.Value));
                if (f.Eingriffe.Count == 0 && f.Hooks.Count == 0)
                {
                    an++;
                    Log.LogInfo($"[{f.Name}] queued ({f.SeWerte.Count} SE values).");
                    // 0.7.0: Startwaren/-gold aus [Startressourcen] in die DE-Tabellen schreiben
                    if (f.Name == "o_start_resources")
                        try { Startressourcen.Anwenden(basis, Config); } catch (Exception e) { Log.LogError("[o_start_resources] " + e); }
                    // 0.8.0: KI repariert Gebäude (C# im Simulationstakt, ruft die Spielfunktion 0xD5030)
                    if (f.Name == "ai_repair")
                        try { KiReparatur.Starten(basis, Config); } catch (Exception e) { Log.LogError("[ai_repair] " + e); }
                    // 0.12.0: Stable Rework – Ritter geben ihren Stallplatz nach [Stall] FreigabeSekunden zurück
                    if (f.Name == "o_stable_rework")
                        try { Stallpferde.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_stable_rework] " + e); }
                    // 0.13.0: KI-Belagerungstürme suchen selbst eine Mauer zum Andocken
                    if (f.Name == "o_repair_all_buildings")
                        try { Reparatur.Starten(basis); } catch (Exception e) { Log.LogError("[o_repair_all_buildings] " + e); }
                    if (f.Name == "o_recruit_stance")
                        try { Rekruten.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_recruit_stance] " + e); }
                    if (f.Name == "o_ally_deliveries")
                        try { Verbuendete.Starten(); } catch (Exception e) { Log.LogError("[o_ally_deliveries] " + e); }
                    if (f.Name == "o_tunneler_protect")
                        try { Tunnelschutz.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_tunneler_protect] " + e); }
                    if (f.Name == "o_projectile_modifier")
                        try { Geschosse.Starten(basis); } catch (Exception e) { Log.LogError("[o_projectile_modifier] " + e); }
                    if (f.Name == "ai_siege_harass_together")
                        try { KiBedraengen.Starten(basis, Config); } catch (Exception e) { Log.LogError("[ai_siege_harass_together] " + e); }
                    if (f.Name == "ai_raid_targets")
                        try { KiRaub.Starten(basis); } catch (Exception e) { Log.LogError("[ai_raid_targets] " + e); }
                    if (f.Name == "ai_moat_repair")
                        try { KiGraben.Starten(basis, Config); } catch (Exception e) { Log.LogError("[ai_moat_repair] " + e); }
                    if (f.Name == "ai_idle_attackers" || f.Name == "ai_ladder_retry")
                        try { KiSturm.Starten(basis, f.Name == "ai_idle_attackers"); } catch (Exception e) { Log.LogError("[" + f.Name + "] " + e); }
                    if (f.Name == "o_gatehouse_reachable_only")
                        try { Torwege.ErreichbarStarten(basis); } catch (Exception e) { Log.LogError("[o_gatehouse_reachable_only] " + e); }
                    if (f.Name == "o_recruit_ranged_fight")
                        try { Rekrutenkampf.FernStarten(basis); } catch (Exception e) { Log.LogError("[o_recruit_ranged_fight] " + e); }
                    if (f.Name == "o_fast_placing")
                        try { Schnellbau.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_fast_placing] " + e); }
                    if (f.Name == "o_wall_flow")
                        try { Mauerfluss.StartenFluss(basis, Config); } catch (Exception e) { Log.LogError("[o_wall_flow] " + e); }
                    if (f.Name == "o_outpost_wall_guards")
                        try { AussenpostenMauern.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_outpost_wall_guards] " + e); }
                    if (f.Name == "o_tunnel_stop_at_walls")
                        try { Tunnelstopp.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_tunnel_stop_at_walls] " + e); }
                    if (f.Name == "o_tunneler_unpickable")
                        try { Graeberauswahl.Starten(basis); } catch (Exception e) { Log.LogError("[o_tunneler_unpickable] " + e); }
                    if (f.Name == "o_trail_missions")
                        try { Kreuzzug.Starten(basis); } catch (Exception e) { Log.LogError("[o_trail_missions] " + e); }
                    if (f.Name == "ai_storage_max")
                        try { KiLager.Starten(basis); } catch (Exception e) { Log.LogError("[ai_storage_max] " + e); }
                    if (f.Name == "o_ai_ally_goods")
                        try { KiWaren.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_ai_ally_goods] " + e); }
                    if (f.Name == "o_ai_ally_relief")
                        try { Verbuendetenhilfe.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_ai_ally_relief] " + e); }
                    if (f.Name == "o_wall_over_workers")
                        try { MauerArbeiter.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_wall_over_workers] " + e); }
                    if (f.Name == "o_siege_tower_escort")
                        try { Turmgeleit.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_siege_tower_escort] " + e); }
                    if (f.Name == "o_tunneler_stance")
                        try { Tunnelhaltung.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_tunneler_stance] " + e); }
                    if (f.Name == "o_random_seed")
                        try { Zufall.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_random_seed] " + e); }
                    if (f.Name == "o_horsearcher_rally_shoot")
                        try { Pferdebogen.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_horsearcher_rally_shoot] " + e); }
                    if (f.Name == "o_gatehouse_ranged_damage")
                        try { Torhausschaden.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_gatehouse_ranged_damage] " + e); }
                    if (f.Name == "o_siege_tent_spots_free")
                        try { Zeltplaetze.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_siege_tent_spots_free] " + e); }
                    if (f.Name == "o_siege_tent_engineers")
                        try { Zeltingenieure.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_siege_tent_engineers] " + e); }
                    if (f.Name == "o_doors_relocate")
                        try { Tueren.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_doors_relocate] " + e); }
                    if (f.Name == "o_farm_soil_red")
                        try { Farmboden.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_farm_soil_red] " + e); }
                    if (f.Name == "o_breach_no_build")
                        try { Bresche.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_breach_no_build] " + e); }
                    if (f.Name == "o_oil_ground_only")
                        try { Oel.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_oil_ground_only] " + e); }
                    if (f.Name == "o_recruit_fight_through" || f.Name == "o_attack_move")
                        try { Kampfmarsch.Starten(basis, f.Name == "o_recruit_fight_through", f.Name == "o_attack_move"); } catch (Exception e) { Log.LogError("[" + f.Name + "] " + e); }
                    if (f.Name == "o_tannery_meat")
                        try { Gerberfleisch.Starten(basis, Config); } catch (Exception e) { Log.LogError("[o_tannery_meat] " + e); }
                    if (f.Name == "o_blacksmith_maces")
                        try { Schmiede.Starten(Config); } catch (Exception e) { Log.LogError("[o_blacksmith_maces] " + e); }
                    if (f.Name == "ai_siege_tower_walls")
                        try { Belagerungstuerme.BefehleStarten(basis, Config); } catch (Exception e) { Log.LogError("[ai_siege_tower_walls] " + e); }
                    continue;
                }
                if (!Anmelden(f))
                    continue;
                if (f.Hooks.Count > 0 && !HoehleAnlegen(basis))
                    continue;
                foreach (var e in f.Eingriffe)
                    Schreiben(new IntPtr(basis.ToInt64() + e.Rva), e.Neu);
                foreach (var h in f.Hooks)
                    HookSetzen(basis, h);
                an++;
                Log.LogInfo($"[{f.Name}] applied ({f.Eingriffe.Count} patches, {f.Hooks.Count} hooks).");
                // 0.7.0: Katapulte zielen selbst – C#-Zielsuche füllt die Tabelle, deren Zeiger im Datenblock KATZ steht
                if (f.Name == "ai_catapult_targets")
                    try { Katapulte.Starten(basis, Datenblock("KATZ"), Config); } catch (Exception e) { Log.LogError("[ai_catapult_targets] " + e); }
                // 0.13.0: Türme docken schräg und entlang der Mauer – C#-Rückruf, Zeiger im Datenblock TURMFN
                if (f.Name == "o_siege_tower_dock")
                    try { Belagerungstuerme.AndockenStarten(basis, Datenblock("TURMFN"), Datenblock("TURMBITS"), Config); } catch (Exception e) { Log.LogError("[o_siege_tower_dock] " + e); }
                if (f.Name == "o_tunnel_collapse_damage")
                    try { Tunneleinsturz.Starten(basis, Datenblock("TUNNELFN"), Config); } catch (Exception e) { Log.LogError("[o_tunnel_collapse_damage] " + e); }
                if (f.Name == "o_siege_tent_range")
                    try { Fernzelte.Starten(basis, Datenblock("REICHFN"), Config); } catch (Exception e) { Log.LogError("[o_siege_tent_range] " + e); }
                if (f.Name == "o_outpost_control")
                    try { Aussenposten.Starten(basis, Datenblock("OPTYPFN"), Datenblock("OPABSTFN"), Datenblock("OPEINZFN"), Datenblock("OPGROESSFN"), Config); } catch (Exception e) { Log.LogError("[o_outpost_control] " + e); }
                if (f.Name == "o_oil_amount")
                    try { OelSchaden.StartenMenge(basis, Datenblock("OELST"), Config); } catch (Exception e) { Log.LogError("[o_oil_amount] " + e); }
                if (f.Name == "o_oil_building_damage")
                    try { OelSchaden.StartenSchaden(basis, Datenblock("OELGEB"), Config); } catch (Exception e) { Log.LogError("[o_oil_building_damage] " + e); }
                if (f.Name == "ai_target_choice")
                    try { KiZielwahl.Starten(basis, Datenblock("ZIELFN"), Datenblock("STARTFN"), Datenblock("RAUBFN"), Config); } catch (Exception e) { Log.LogError("[ai_target_choice] " + e); }
                if (f.Name == "ai_wall_assault")
                    try { KiMauersturm.Starten(basis, Datenblock("WAHLFN"), Datenblock("LORDMASKE"), Datenblock("FURTMASKE")); } catch (Exception e) { Log.LogError("[ai_wall_assault] " + e); }
                if (f.Name == "ai_recruit_policy")
                    try { KiRekruten.Starten(basis, Datenblock("AUSFMASKE")); } catch (Exception e) { Log.LogError("[ai_recruit_policy] " + e); }
                if (f.Name == "ai_towerengines")
                    try { Turmgeraete.Starten(basis, Datenblock("TGBAU"), Datenblock("TGZELT")); } catch (Exception e) { Log.LogError("[ai_towerengines] " + e); }
                if (f.Name == "ai_rally_distance")
                    try { KiSammeln.Starten(basis, Datenblock("SAMMELFN")); } catch (Exception e) { Log.LogError("[ai_rally_distance] " + e); }
                if (f.Name == "ai_lord_hunt")
                    try { KiLordjagd.Starten(basis, Datenblock("LORDZU")); } catch (Exception e) { Log.LogError("[ai_lord_hunt] " + e); }
                if (f.Name == "ai_siege_tent_retry")
                    try { Zeltversuch.Starten(basis, Datenblock("ZVERSUCHFN"), Config); } catch (Exception e) { Log.LogError("[ai_siege_tent_retry] " + e); }
                if (f.Name == "o_projectile_target_bias")
                    try { GeschossZiele.Starten(basis, Datenblock("GZIELTAB")); } catch (Exception e) { Log.LogError("[o_projectile_target_bias] " + e); }
                if (f.Name == "o_gatehouse_enemy_routes")
                    try { Torwege.WegeStarten(basis, Datenblock("TORWEGFN")); } catch (Exception e) { Log.LogError("[o_gatehouse_enemy_routes] " + e); }
                if (f.Name == "o_recruit_run")
                    try { Rekrutenkampf.RennenStarten(basis); } catch (Exception e) { Log.LogError("[o_recruit_run] " + e); }
                if (f.Name == "ai_attackwave")
                    try
                    {
                        KiTaktik.Standard("AttackWave", 7, "ai_attackwave (rounds need ai_wall_assault): of every this many target choices in the wall assault, 4 walls, 2 towers/gates, the rest buildings (6 = no buildings, 7 = one of seven, below 6 fewer towers). An AI's BuildingParts takes precedence.", 1, 100);
                        KiMauersturm.Angriffswelle = true;
                        if (!(_funktionen.Find(x => x.Name == "ai_wall_assault")?.An.Value ?? false)) Log.LogWarning("[ai_attackwave] ai_wall_assault is off - only the splitting of wall pieces works, not the attack rounds.");
                    }
                    catch (Exception e) { Log.LogError("[ai_attackwave] " + e); }
                if (f.Name == "o_worker_unstuck")
                    try { Wege.ArbeiterStarten(basis, Datenblock("WEGHAENGT"), Config); } catch (Exception e) { Log.LogError("[o_worker_unstuck] " + e); }
                if (f.Name == "o_path_rebuild_limit")
                    try { Wege.NeuaufbauStarten(basis, Datenblock("WEGBREMSE"), Config); } catch (Exception e) { Log.LogError("[o_path_rebuild_limit] " + e); }
                if (f.Name == "u_assassins_resume")
                    try { Wege.AssassinenStarten(basis, Datenblock("ASSZIEL"), Datenblock("ASSWEITER"), Config); } catch (Exception e) { Log.LogError("[u_assassins_resume] " + e); }
                if (f.Name == "u_assassins_shortcut")
                    try { Wege.AbkuerzungStarten(basis, Datenblock("ASSWEG"), Config); } catch (Exception e) { Log.LogError("[u_assassins_shortcut] " + e); }
                if (f.Name == "ai_defender_behaviour")
                    try { KiVerteidiger.Starten(basis, Datenblock("VROLLE"), Datenblock("VBEWEG"), Config); } catch (Exception e) { Log.LogError("[ai_defender_behaviour] " + e); }
                if (f.Name == "ai_running_units")
                    try { KiRennen.Starten(basis, Datenblock("LAUF"), Config); } catch (Exception e) { Log.LogError("[ai_running_units] " + e); }
                if (f.Name == "o_wall_repair_only")
                    try { Mauerfluss.StartenNurReparatur(basis, Datenblock("MREPFN")); } catch (Exception e) { Log.LogError("[o_wall_repair_only] " + e); }
                if (f.Name == "o_crenel_heights")
                    try { Zinnenhoehe.Starten(basis, Datenblock("ZINNEFN")); } catch (Exception e) { Log.LogError("[o_crenel_heights] " + e); }
                if (f.Name == "o_wall_paths")
                    try { Mauerwege.Starten(basis, Datenblock("WEGEFN"), Config); } catch (Exception e) { Log.LogError("[o_wall_paths] " + e); }
                if (f.Name == "o_crenel_walkable")
                    try { Mauerwege.StartenBegehbar(basis, Config); } catch (Exception e) { Log.LogError("[o_crenel_walkable] " + e); }
                if (f.Name == "o_outpost_jobs")
                    try { AussenpostenWellen.Starten(basis, Datenblock("OPSTARTFN"), Datenblock("OPLENKFN"), Config); } catch (Exception e) { Log.LogError("[o_outpost_jobs] " + e); }
                if (f.Name == "o_shift_waypoints")
                    try { Wegpunkte.Starten(basis, Datenblock("WEGPFN")); } catch (Exception e) { Log.LogError("[o_shift_waypoints] " + e); }
                if (f.Name == "o_editor_herds")
                    try { EditorHerden.Starten(Datenblock("HERDE")); } catch (Exception e) { Log.LogError("[o_editor_herds] " + e); }
                if (f.Name == "o_editor_eraser")
                    try { EditorRadierer.Starten(Datenblock("RADMASKE"), Datenblock("RADTYPEN")); } catch (Exception e) { Log.LogError("[o_editor_eraser] " + e); }
                if (f.Name == "o_tunnel_cave_in")
                    try { Tunneleinfall.Starten(basis, Datenblock("EINFALLFN"), Config); } catch (Exception e) { Log.LogError("[o_tunnel_cave_in] " + e); }
                if (f.Name == "o_tunneler_attack_button")
                    try { Tunnelknopf.Starten(Datenblock("ANGRHIER")); } catch (Exception e) { Log.LogError("[o_tunneler_attack_button] " + e); }
                if (f.Name == "o_recorder")
                    try { Rekorder.Starten(basis, Datenblock("RECTAKT"), Datenblock("RECBEF"), Datenblock("RECSPERR"), Datenblock("RECLADE")); } catch (Exception e) { Log.LogError("[o_recorder] " + e); }
                if (f.Name == "o_map_bans")
                    try { Kartenverbote.Starten(basis, Datenblock("KVVOR"), Datenblock("KVNACH"), Datenblock("KVKI"), Config); } catch (Exception e) { Log.LogError("[o_map_bans] " + e); }
                if (f.Name == "ai_siege_screen")
                    try { KiGeraeteschutz.Starten(basis, Datenblock("SCHIRMFN"), Config); } catch (Exception e) { Log.LogError("[ai_siege_screen] " + e); }
                if (f.Name == "o_wall_any_angle")
                    try { Mauerwinkel.Starten(basis, Datenblock("WBRESFN"), Config); } catch (Exception e) { Log.LogError("[o_wall_any_angle] " + e); }
                if (f.Name == "o_wall_repair_keep")
                    try { Mauerreparatur.Starten(basis, Datenblock("WALLFN"), Config); } catch (Exception e) { Log.LogError("[o_wall_repair_keep] " + e); }
                if (f.Name == "o_firemen_spread")
                    try { Feuerwehr.Starten(basis, Datenblock("FEUERFN"), Config); } catch (Exception e) { Log.LogError("[o_firemen_spread] " + e); }
                if (f.Name == "ai_ox_tethers_dynamic")
                    try { Ochsenjoche.Starten(basis, Datenblock("OXT"), Datenblock("OXTSTART"), Config); } catch (Exception e) { Log.LogError("[ai_ox_tethers_dynamic] " + e); }
                // 0.9.0: verbesserter Einkauf – C# setzt Wunschmengen je Werkstatt-Zahl, alte Regeln per Eingriffe aus
                if (f.Name == "ai_tunnel_meeting")
                    try { Tunnelziel.Starten(basis, Datenblock("TUNFN"), Config); } catch (Exception e) { Log.LogError("[ai_tunnel_meeting] " + e); }
                if (f.Name == "ai_improved_resource_purchase")
                    try { Rohstoffkauf.Starten(basis, Config); } catch (Exception e) { Log.LogError("[ai_improved_resource_purchase] " + e); }
            }
            Log.LogInfo($"UcpDE: {an} of {_funktionen.Count} functions active (registry: {Angemeldet} registered, {Konflikte} conflicts).");
            if (_seOffen.Count > 0)
                SeWerteHalten();
        }

        // ---- 0.6.0: SE-Werte. Der GameGlobalsManager entsteht erst mit dem SE; danach alle 2 s prüfen und bei Abweichung
        // (z. B. SE setzt Werte beim Missionsstart zurück) erneut per Push setzen. Zugriff per Reflexion (keine harte SE-Abhängigkeit).
        private readonly List<(string Funktion, string Name, int Wert)> _seOffen = new List<(string, string, int)>();
        internal static int SeGesetzt, SeNachgesetzt;

        private void SeWerteHalten()
        {
            new System.Threading.Thread(() =>
            {
                Type gm = null;
                object inst = null;
                for (int i = 0; i < 600 && inst == null; i++)
                {
                    try
                    {
                        gm = gm ?? Type.GetType("SHCDESE.GameGlobals.GameGlobalsManager, SHCDESE");
                        inst = gm?.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null);
                    }
                    catch { }
                    if (inst == null) System.Threading.Thread.Sleep(1000);
                }
                if (inst == null) { Log.LogError("SE GameGlobalsManager not found - SE values not set."); return; }
                var werte = new List<(string F, string N, int W, object V, System.Reflection.MethodInfo Get, System.Reflection.MethodInfo Push)>();
                foreach (var o in _seOffen)
                {
                    object v = gm.GetProperty(o.Name)?.GetValue(inst) ?? gm.GetField(o.Name)?.GetValue(inst);
                    var get = v?.GetType().GetMethod("GetValue", Type.EmptyTypes);
                    var push = v?.GetType().GetMethod("Push", new[] { typeof(int) });
                    if (get == null || push == null) { Log.LogWarning($"[{o.Funktion}] SE value {o.Name} not found - skipped."); continue; }
                    werte.Add((o.Funktion, o.Name, o.Wert, v, get, push));
                }
                bool erst = true;
                while (true)
                {
                    foreach (var w in werte)
                    {
                        try
                        {
                            int ist = (int)w.Get.Invoke(w.V, null);
                            if (ist == w.W) continue;
                            w.Push.Invoke(w.V, new object[] { w.W });
                            if (erst) { SeGesetzt++; Log.LogInfo($"[{w.F}] SE {w.N}: {ist} → {w.W}"); }
                            else { SeNachgesetzt++; if (SeNachgesetzt <= 20) Log.LogInfo($"[{w.F}] SE {w.N} again {ist} -> {w.W} (re-applied)"); }
                        }
                        catch (Exception e) { Log.LogWarning($"[{w.F}] SE {w.N}: {e.InnerException?.Message ?? e.Message}"); }
                    }
                    erst = false;
                    System.Threading.Thread.Sleep(2000);
                }
            }) { IsBackground = true, Name = "UcpDE-SE" }.Start();
        }

        // 0.5.0: jede Funktion vor dem Schreiben in APIShareds NativeSiteRegistry anmelden (Modus Exclusive, je Eingriff/Hook
        // die geschriebene Spanne). Konflikt mit einem anderen Besitzer → Funktion bleibt aus (Vanilla), Warnung im Log.
        // Ohne APIShared (oder ältere Version ohne Registry) wird wie bisher angewendet. Zugriff per Reflexion, damit UcpDE
        // keine harte Abhängigkeit hat.
        private static bool _registryGeprueft;
        private static System.Reflection.MethodInfo _register;
        private static Type _spanTyp, _modeTyp;
        internal static int Angemeldet, Konflikte;

        private bool Anmelden(Funktion f)
        {
            if (!_registryGeprueft)
            {
                _registryGeprueft = true;
                try
                {
                    Type reg = Type.GetType("APIShared.NativeSites.NativeSiteRegistry, APIShared");
                    _spanTyp = Type.GetType("APIShared.NativeSites.NativeSiteSpan, APIShared");
                    _modeTyp = Type.GetType("APIShared.NativeSites.NativeSiteMode, APIShared");
                    if (reg != null && _spanTyp != null && _modeTyp != null)
                    {
                        Type liste = typeof(IReadOnlyList<>).MakeGenericType(_spanTyp);
                        _register = reg.GetMethod("Register", new[] { typeof(string), typeof(string), liste });
                    }
                    Log.LogInfo(_register != null ? "APIShared NativeSiteRegistry found - sites will be registered."
                                                  : "APIShared NativeSiteRegistry not available - sites are written without registration.");
                }
                catch (Exception e) { Log.LogWarning("NativeSiteRegistry not usable: " + e.Message); _register = null; }
            }
            if (_register == null)
                return true;
            try
            {
                var spannen = new List<(long Rva, int Laenge)>();
                foreach (var e in f.Eingriffe) spannen.Add((e.Rva, e.Neu.Length));
                foreach (var h in f.Hooks) spannen.Add((h.Rva, h.Orig.Length));
                Array arr = Array.CreateInstance(_spanTyp, spannen.Count);
                object exclusive = Enum.ToObject(_modeTyp, 0);
                for (int i = 0; i < spannen.Count; i++)
                    arr.SetValue(Activator.CreateInstance(_spanTyp, (int)spannen[i].Rva, spannen[i].Laenge, exclusive, null), i);
                object res = _register.Invoke(null, new object[] { "xcara.ucpde", f.Name, arr });
                bool ok = (bool)res.GetType().GetProperty("Succeeded").GetValue(res);
                string status = res.GetType().GetProperty("Status").GetValue(res)?.ToString();
                if (ok) { Angemeldet++; return true; }
                Konflikte++;
                object konflikt = res.GetType().GetProperty("Conflict")?.GetValue(res);
                Log.LogWarning($"[{f.Name}] NativeSiteRegistry: {status} - function NOT applied (stays vanilla). Conflict: {konflikt}");
                return false;
            }
            catch (Exception e)
            {
                Log.LogWarning($"[{f.Name}] registration failed ({e.GetType().Name}: {e.InnerException?.Message ?? e.Message}) - applied without registration.");
                return true;
            }
        }

        internal static unsafe void Schreiben32(int* adr, int wert) => Schreiben(new IntPtr(adr), BitConverter.GetBytes(wert));

        private static void Schreiben(IntPtr adr, byte[] daten)
        {
            VirtualProtect(adr, new UIntPtr((uint)daten.Length), 0x40, out uint alt);
            Marshal.Copy(daten, 0, adr, daten.Length);
            VirtualProtect(adr, new UIntPtr((uint)daten.Length), alt, out _);
            FlushInstructionCache(GetCurrentProcess(), adr, new UIntPtr((uint)daten.Length));
        }

        // Speicher für Code-Höhlen innerhalb ±2 GB um das Modul (JMP rel32 erreicht sie)
        private bool HoehleAnlegen(IntPtr basis)
        {
            if (_hoehle != IntPtr.Zero)
                return true;
            long b = basis.ToInt64();
            for (long schritt = 1; schritt < 0x6000; schritt++)
                foreach (long ziel in new[] { b - schritt * 0x10000, b + 0x8000000 + schritt * 0x10000 })
                {
                    if (ziel <= 0x10000)
                        continue;
                    IntPtr p = VirtualAlloc(new IntPtr(ziel), new UIntPtr(HoehleGroesse), 0x3000, 0x40);
                    if (p == IntPtr.Zero)
                        continue;
                    if (Math.Abs(p.ToInt64() - b) < 0x70000000)
                    {
                        _hoehle = p;
                        Log.LogInfo($"Code cave at 0x{p.ToInt64():X}");
                        return true;
                    }
                }
            Log.LogError("No memory for a code cave found near CrusaderDE.dll - functions with hooks not applied.");
            return false;
        }

        private static byte[] Sprung(long von, long nach)
        {
            var b = new byte[5];
            b[0] = 0xE9;
            BitConverter.GetBytes((int)(nach - (von + 5))).CopyTo(b, 1);
            return b;
        }

        private void HookSetzen(IntPtr basis, Hook h)
        {
            long stelle = basis.ToInt64() + h.Rva;
            long ziel = _hoehle.ToInt64() + _hoehleBelegt;
            var liste = new List<byte>();
            bool eigeneSpruenge = false;
            foreach (var t in h.CodeText.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (t.StartsWith("%"))
                {
                    long rel = Datenblock(t.Substring(1)) - (ziel + liste.Count + 4);
                    liste.AddRange(BitConverter.GetBytes((int)rel));
                }
                else if (t.StartsWith("@"))
                {
                    long zielRva = Convert.ToInt64(t.Substring(1), 16);
                    long rel = basis.ToInt64() + zielRva - (ziel + liste.Count + 4);
                    liste.AddRange(BitConverter.GetBytes((int)rel));
                    eigeneSpruenge = true;
                }
                else
                    liste.Add(Convert.ToByte(t, 16));
            }
            if (!eigeneSpruenge)
            {
                liste.AddRange(h.Orig);   // Originalbefehle (müssen positionsunabhängig sein)
                liste.AddRange(Sprung(ziel + liste.Count, stelle + h.Orig.Length));
            }
            var code = liste.ToArray();
            Marshal.Copy(code, 0, new IntPtr(ziel), code.Length);
            _hoehleBelegt += (code.Length + 15) & ~15;
            var patch = new byte[h.Orig.Length];
            Sprung(stelle, ziel).CopyTo(patch, 0);
            for (int i = 5; i < patch.Length; i++)
                patch[i] = 0x90;
            Schreiben(new IntPtr(stelle), patch);
        }

        private static bool Gleich(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }
}
