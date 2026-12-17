// o_editor_autosave – Karteneditor: eine benannte (geladene oder schon gespeicherte) Karte alle [Autosave] EditorMinuten als
// „<Name>_autosave.map“ in den Kartenordner sichern; nach dem eigenen Speichern wird diese Sicherung wieder entfernt.
// Idee wie UCP3 „Autosave“ (nur README gelesen), eigene Umsetzung in C#.
// Schutz eigener Karten: das Spiel schreibt zuerst in eine Datei im Temp-Ordner. Überschrieben/gelöscht wird im Kartenordner nur eine Datei,
// deren Name auf „_autosave(_N).map“ endet UND die in der Merkliste (BepInEx\config\xcara.ucpde.editor_autosave.txt) mit genau dieser Länge
// und Schreibzeit steht – also von uns stammt und seitdem unverändert ist. Alles andere bleibt; dann wird ein anderer Name genommen
// (_autosave_2 … _5) oder gar nicht gesichert. Eine Sicherung aus einer früheren Sitzung, die neuer ist als die geladene Karte
// (nicht gespeicherte Arbeit, z. B. nach Absturz), bleibt ebenfalls stehen.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using CrusaderDE;

namespace UcpDE
{
    internal static class EditorAutosave
    {
        internal static int Gesichert;
        private static ConfigEntry<int> _minuten;
        private static string _name = "", _letzte = "";
        private static DateTime _quelleZeit = DateTime.MinValue, _vorSpeichern;
        private static bool _geaendert, _mapChangedVorher, _aussetzen, _fehler;
        private static float _uhr;
        private static readonly HashSet<string> _sitzung = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // Sicherungen dieser Bearbeitung
        private static readonly Regex NameRx = new Regex("_autosave(_[2-5])?\\.map$", RegexOptions.IgnoreCase);

        private static string Merkliste => Path.Combine(BepInEx.Paths.ConfigPath, "xcara.ucpde.editor_autosave.txt");
        private static string Kartenordner => ConfigSettings.GetUserMapsPath();

        internal static void Starten(ConfigFile cfg)
        {
            _minuten = cfg.Bind("Autosave", "EditorMinutes", 5, new ConfigDescription("o_editor_autosave: interval between backups of a map in the editor, in minutes.", new AcceptableValueRange<int>(1, 60)));
            var h = new Harmony("xcara.ucpde.editorautosave");
            var ich = typeof(EditorAutosave);
            h.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.loadMapIntoEditor)), postfix: new HarmonyMethod(ich, nameof(Geladen)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.createNewMap)), postfix: new HarmonyMethod(ich, nameof(NeueKarte)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.SaveSaveGameOrMap)), prefix: new HarmonyMethod(ich, nameof(VorSpeichern)), postfix: new HarmonyMethod(ich, nameof(NachSpeichern)));
            h.Patch(AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.PlaceMapperItem)), postfix: new HarmonyMethod(ich, nameof(Gesetzt)));
            EditorAnzeige.Anmelden(cfg, Bild, () => _letzte);
            Plugin.Log.LogInfo("[o_editor_autosave] active, every " + _minuten.Value + " minutes.");
        }

        // ---------------------------------------------------------------- Ereignisse
        private static void Beginn(string name, DateTime quelleZeit)
        {
            _name = name ?? ""; _quelleZeit = quelleZeit; _geaendert = false; _aussetzen = false; _uhr = 0f; _letzte = "";
            _sitzung.Clear();
        }

        private static void Geladen(string filename, bool __result)
        {
            if (!__result) return;
            try { Beginn(Path.GetFileNameWithoutExtension(filename), File.Exists(filename) ? File.GetLastWriteTimeUtc(filename) : DateTime.MinValue); }
            catch (Exception e) { _name = ""; Melden(e); }
        }

        private static void NeueKarte() => Beginn("", DateTime.MinValue);

        private static void Gesetzt(bool constructingOnly) { if (!constructingOnly) _geaendert = true; }

        private static void VorSpeichern() => _vorSpeichern = DateTime.UtcNow;

        private static void NachSpeichern(string path, bool tempLockOnly, bool mapSave)
        {
            try
            {
                if (!mapSave || tempLockOnly || !EditorAnzeige.ImEditor) return;
                if (!string.Equals(Voll(Path.GetDirectoryName(path)), Voll(Kartenordner), StringComparison.OrdinalIgnoreCase)) return;   // z. B. Workshop-Ordner
                if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) < _vorSpeichern.AddSeconds(-3))
                {
                    Plugin.Log.LogWarning("[o_editor_autosave] Saving of " + path + " not confirmed - backup stays.");
                    return;
                }
                SicherungenLoeschen();
                Beginn(Path.GetFileNameWithoutExtension(path), File.GetLastWriteTimeUtc(path));
            }
            catch (Exception e) { Melden(e); }
        }

        private static void Bild()
        {
            if (!EditorAnzeige.ImEditor || _name.Length == 0 || _aussetzen) return;
            bool mc = EditorDirector.instance.mapChanged;
            if (mc && !_mapChangedVorher) _geaendert = true;      // nur der Wechsel: das Spiel setzt den Merker erst beim eigenen Speichern zurück
            _mapChangedVorher = mc;
            var mv = MainViewModel.Instance;
            if (!_geaendert || Director.instance.Paused || !Application.isFocused || mv.Show_HUD_LoadSaveRequester || mv.Show_HUD_IngameMenu) return;
            _uhr += Time.unscaledDeltaTime;
            if (_uhr < _minuten.Value * 60f || Input.GetMouseButton(0) || Input.GetMouseButton(1)) return;   // nicht mitten im Pinselstrich
            _uhr = 0f;
            Sichern();
        }

        // ---------------------------------------------------------------- Sichern
        private static void Sichern()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "UcpDE"), temp = Path.Combine(dir, "editor_autosave_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".map");
                Directory.CreateDirectory(dir);
                if (File.Exists(temp)) File.Delete(temp);
                // wie EditorDirector.SaveSaveGameOrMap, aber ohne Kartennamen, currentFileName und mapChanged anzufassen
                float zoom = PerfectPixelWithZoom.instance.getZoom();
                Vector2Int mitte = CameraControls2D.instance.getScreenXYForSaveCentring((int)((float)(Screen.width / 64) / zoom), (int)((float)(Screen.height / 16) / zoom));
                int cx = -1, cy = -1;
                GameMap.instance.getRotationCentre(ref cx, ref cy);
                bool ok = EngineInterface.SaveSaveGame(temp, mitte.x, mitte.y, cx, cy, false, false, true);
                if (!ok || !File.Exists(temp) || new FileInfo(temp).Length == 0) { Plugin.Log.LogWarning("[o_editor_autosave] the game wrote no backup."); return; }
                string ziel = Ablegen(temp, Kartenordner, _name, _quelleZeit);
                File.Delete(temp);
                if (ziel.Length == 0)
                {
                    _aussetzen = true; _letzte = Sprache.T("Autosave: no free name", "Autosave: kein freier Name");
                    Plugin.Log.LogWarning("[o_editor_autosave] no free backup name for " + _name + " - existing files are not overwritten.");
                    return;
                }
                _geaendert = false;
                Gesichert++;
                _letzte = "Autosave " + DateTime.Now.ToString("HH:mm") + ": " + Path.GetFileName(ziel);
                Plugin.Log.LogInfo("[o_editor_autosave] " + ziel);
            }
            catch (Exception e) { Melden(e); }
        }

        // Temp-Datei als <name>_autosave.map ablegen; Rückgabe Ziel oder "" (kein Name frei). Auch für den Abnahmetest.
        internal static string Ablegen(string temp, string ordner, string name, DateTime quelleZeit)
        {
            for (int n = 1; n <= 5; n++)
            {
                string ziel = Voll(Path.Combine(ordner, name + "_autosave" + (n > 1 ? "_" + n : "") + ".map"));
                if (File.Exists(ziel))
                {
                    if (!Eigene(ziel)) continue;                                                              // fremd oder verändert
                    if (!_sitzung.Contains(ziel) && File.GetLastWriteTimeUtc(ziel) > quelleZeit) continue;    // ungespeicherte Arbeit von früher
                }
                string neu = ziel + ".neu";
                File.Copy(temp, neu, true);
                if (File.Exists(ziel))
                {
                    if (!Eigene(ziel)) { File.Delete(neu); continue; }
                    File.Delete(ziel);
                }
                File.Move(neu, ziel);            // überschreibt nie
                Merken(ziel);
                _sitzung.Add(ziel);
                return ziel;
            }
            return "";
        }

        // nach dem eigenen Speichern: nur unveränderte eigene Sicherungen dieser Bearbeitung entfernen
        internal static int SicherungenLoeschen()
        {
            int n = 0;
            foreach (string p in _sitzung.ToList())
                if (File.Exists(p) && Eigene(p)) { File.Delete(p); n++; Plugin.Log.LogInfo("[o_editor_autosave] Map saved, backup removed: " + p); }
            _sitzung.Clear();
            return n;
        }

        // ---------------------------------------------------------------- Merkliste
        private static string Voll(string p) => Path.GetFullPath(p).TrimEnd('\\', '/');

        private static string Zeile(string p)
        {
            var f = new FileInfo(p);
            return f.FullName + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks;
        }

        private static bool Eigene(string p)
            => NameRx.IsMatch(p) && File.Exists(Merkliste) && File.ReadAllLines(Merkliste).Contains(Zeile(p), StringComparer.OrdinalIgnoreCase);

        private static void Merken(string p)
        {
            var alt = File.Exists(Merkliste) ? File.ReadAllLines(Merkliste) : new string[0];
            File.WriteAllLines(Merkliste, alt.Where(z => !z.StartsWith(p + "|", StringComparison.OrdinalIgnoreCase) && z.IndexOf('|') > 0 && File.Exists(z.Substring(0, z.IndexOf('|')))).Concat(new[] { Zeile(p) }));
        }

        private static void Melden(Exception e)
        {
            if (_fehler) return;
            _fehler = true; Plugin.Log.LogError("[o_editor_autosave] " + e);
        }
    }
}
