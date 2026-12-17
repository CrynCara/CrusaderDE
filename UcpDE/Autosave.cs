// o_autosave_rotation – mehrere Autospeicherstände reihum aufbewahren.
// Idee wie UCP3 „Autosave“ (Monsterfish/Krarilotus, MIT); eigene Umsetzung für DE ohne Eingriff ins Spiel:
// Das Spiel schreibt seine Autospeicherung selbst (Namen im Spielcode: „autosave“, „autosave.msv“, „autosave%d.msv“)
// in den Spielstandordner (Application.persistentDataPath\Saves). Ein Dateiwächter wartet, bis eine Datei „autosave*“
// fertig geschrieben ist (Größe 2 s unverändert), und kopiert sie nach „Autosave_Rotation_<n><Endung>“, n = 1 … [Autosave]
// Anzahl reihum (der älteste wird überschrieben). Die Kopien erscheinen im Laden-Dialog wie normale Spielstände.
using System;
using System.IO;
using System.Threading;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static class Autosave
    {
        internal static int Kopiert;
        private static FileSystemWatcher _waechter;
        private static ConfigEntry<int> _anzahl;
        private static ConfigEntry<bool> _loggen;
        private static string _ordner;
        private static int _naechster = 1;
        private static readonly object _sperre = new object();

        // Unity-Thread (Application.persistentDataPath)
        internal static void Starten(ConfigFile cfg)
        {
            _anzahl = cfg.Bind("Autosave", "Count", 5, "This many autosaves are kept in rotation (1-20).");
            _loggen = cfg.Bind("Autosave", "Log", true, "Write copies to the log.");
            _ordner = Path.Combine(UnityEngine.Application.persistentDataPath, "Saves");
            Directory.CreateDirectory(_ordner);
            _naechster = NaechsterPlatz();
            _waechter = new FileSystemWatcher(_ordner, "autosave*") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName, IncludeSubdirectories = false };
            _waechter.Changed += (s, e) => Merken(e.FullPath);
            _waechter.Created += (s, e) => Merken(e.FullPath);
            _waechter.Renamed += (s, e) => Merken(e.FullPath);
            _waechter.EnableRaisingEvents = true;
            Plugin.Log.LogInfo($"[o_autosave_rotation] watching {_ordner}, {Math.Max(1, Math.Min(20, _anzahl.Value))} slots, next {_naechster}.");
        }

        // der Platz nach dem jüngsten vorhandenen Rotationsstand
        private static int NaechsterPlatz()
        {
            int n = Math.Max(1, Math.Min(20, _anzahl.Value)), best = 0;
            DateTime jung = DateTime.MinValue;
            for (int i = 1; i <= n; i++)
                foreach (string f in Directory.GetFiles(_ordner, "Autosave_Rotation_" + i + ".*"))
                {
                    DateTime t = File.GetLastWriteTimeUtc(f);
                    if (t > jung) { jung = t; best = i; }
                }
            return best % n + 1;
        }

        private static string _wartend;
        private static Timer _uhr;

        private static void Merken(string pfad)
        {
            if (Path.GetFileName(pfad).StartsWith("Autosave_Rotation_", StringComparison.OrdinalIgnoreCase)) return;
            lock (_sperre)
            {
                _wartend = pfad;
                if (_uhr == null) _uhr = new Timer(_ => Pruefen(), null, 2000, Timeout.Infinite);
                else _uhr.Change(2000, Timeout.Infinite);   // erst kopieren, wenn 2 s nichts mehr geschrieben wurde
            }
        }

        private static void Pruefen()
        {
            string pfad;
            lock (_sperre) pfad = _wartend;
            try
            {
                if (pfad == null || !File.Exists(pfad)) return;
                int n = Math.Max(1, Math.Min(20, _anzahl.Value));
                int platz;
                lock (_sperre) { platz = _naechster; _naechster = _naechster % n + 1; _wartend = null; }
                string ziel = Path.Combine(_ordner, "Autosave_Rotation_" + platz + Path.GetExtension(pfad));
                foreach (string alt in Directory.GetFiles(_ordner, "Autosave_Rotation_" + platz + ".*"))
                    if (!string.Equals(alt, ziel, StringComparison.OrdinalIgnoreCase)) File.Delete(alt);
                File.Copy(pfad, ziel, true);
                Kopiert++;
                if (_loggen.Value) Plugin.Log.LogInfo($"[o_autosave_rotation] {Path.GetFileName(pfad)} → {Path.GetFileName(ziel)}");
            }
            catch (Exception e) { Plugin.Log.LogWarning("[o_autosave_rotation] Copy failed: " + e.Message); }
        }
    }
}
