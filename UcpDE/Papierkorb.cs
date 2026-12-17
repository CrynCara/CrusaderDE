// o_save_recyclebin – Papierkorb im Laden-/Speichern-Dialog.
// Idee wie UCP3-Modul „Autosave“ (Teil Papierkorb/Wiederherstellen, MIT; Code nicht übernommen): Entf verschiebt den markierten
// Spielstand bzw. die markierte Karte in den Unterordner „Papierkorb“ (Name mit Zeitstempel davor), Strg+Z holt die zuletzt
// gelöschte Datei zurück (belegter Name → „… (wiederhergestellt)“). DE liest Spielstände/Karten nicht rekursiv
// (MapFileManager, Directory.GetFiles), eine verschobene Datei verschwindet also aus der Liste; danach wird sie neu gefüllt.
// Strg+O öffnet den Explorer mit der markierten Datei (sonst den Spielstandordner).
// Endgültig gelöscht wird beim Spielstart nach [Papierkorb] TageBisLoeschen (0 = nie). Mehrspieler-Ladelisten bleiben unberührt.
// Harmony-Postfix auf HUD_LoadSaveRequester.Update (Unity-Thread; wird nur bei offenem Dialog aufgerufen).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using CrusaderDE;

namespace UcpDE
{
    internal static class Papierkorb
    {
        internal const string Ordner = "RecycleBin";
        internal static int Geloescht, Zurueck;
        internal static string Letzte = "";
        private static ConfigEntry<int> _tage;
        private static FieldInfo _liste, _typ, _filter;
        private static MethodInfo _fuellen;
        private static readonly List<(string Ziel, string Original)> _verlauf = new List<(string, string)>();
        private static bool _fehler;

        internal static void Starten(ConfigFile cfg)
        {
            _tage = cfg.Bind("RecycleBin", "DaysUntilDelete", 0, new ConfigDescription("o_save_recyclebin: files in the recycle bin older than this many days are deleted permanently at game start (0 = never).", new AcceptableValueRange<int>(0, 3650)));
            var t = typeof(HUD_LoadSaveRequester);
            _liste = AccessTools.Field(t, "RefFileLists");
            _typ = AccessTools.Field(t, "requesterType");
            _filter = AccessTools.Field(t, "RefSearchFilter");
            _fuellen = AccessTools.Method(t, "populateList");
            var h = new Harmony("xcara.ucpde.papierkorb");
            h.Patch(AccessTools.Method(t, nameof(HUD_LoadSaveRequester.Update)), postfix: new HarmonyMethod(typeof(Papierkorb), nameof(Postfix)));
            // Dateiwächter des Spiels: Pfade im Papierkorb nie eintragen
            foreach (var m in new[] { "UpdateUserSave", "UpdateUserMap", "UpdateUserMPSave" })
            {
                var mi = AccessTools.Method(typeof(MapFileManager), m);
                if (mi != null) h.Patch(mi, prefix: new HarmonyMethod(typeof(Papierkorb), nameof(NichtImPapierkorb)));
            }
            try { Aufraeumen(new[] { Path.Combine(Application.persistentDataPath, "Saves"), Path.Combine(Application.persistentDataPath, "Maps") }); } catch { }
            Plugin.Log.LogInfo("[o_save_recyclebin] active (Del = recycle bin, Ctrl+Z = restore, Ctrl+O = open folder).");
        }

        private static void Postfix(HUD_LoadSaveRequester __instance)
        {
            try
            {
                bool entf = Input.GetKeyDown(KeyCode.Delete);
                bool strg = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                bool zurueck = Input.GetKeyDown(KeyCode.Z) && strg;
                bool ordner = Input.GetKeyDown(KeyCode.O) && strg;
                if (!entf && !zurueck && !ordner) return;
                var typ = _typ.GetValue(__instance)?.ToString() ?? "";
                if (typ.Contains("Multiplayer")) return;
                if (_filter.GetValue(__instance) is Noesis.UIElement tb && tb.IsKeyboardFocusWithin) return;   // Tippen im Suchfeld
                var liste = _liste.GetValue(__instance) as Noesis.ListView;
                if (ordner)
                {
                    var fo = (liste?.SelectedItem as FileRow)?.fileHeader;
                    string pfad = fo?.filePath?.Replace('/', Path.DirectorySeparatorChar);
                    if (!string.IsNullOrEmpty(pfad) && File.Exists(pfad)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + pfad + "\"");
                    else System.Diagnostics.Process.Start("explorer.exe", Path.Combine(Application.persistentDataPath, "Saves").Replace('/', Path.DirectorySeparatorChar));
                    return;
                }
                if (entf)
                {
                    var fh = (liste?.SelectedItem as FileRow)?.fileHeader;
                    if (fh == null || string.IsNullOrEmpty(fh.filePath)) return;
                    Wegwerfen(fh.filePath);
                }
                else Zurueckholen();
                _fuellen?.Invoke(__instance, null);
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_save_recyclebin] " + ex); } }
        }

        private static bool NichtImPapierkorb(string file)
            => file == null || file.Replace('/', Path.DirectorySeparatorChar).IndexOf(Path.DirectorySeparatorChar + Ordner + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) < 0;

        // auch für den Test: Datei in den Papierkorb ihres Ordners verschieben
        internal static string Wegwerfen(string pfad)
        {
            if (!File.Exists(pfad)) return "";
            string dir = Path.Combine(Path.GetDirectoryName(pfad), Ordner);
            Directory.CreateDirectory(dir);
            string ziel = Path.Combine(dir, DateTime.Now.ToString("yyMMdd_HHmmss") + "_" + Path.GetFileName(pfad));
            for (int n = 2; File.Exists(ziel); n++) ziel = Path.Combine(dir, DateTime.Now.ToString("yyMMdd_HHmmss") + "-" + n + "_" + Path.GetFileName(pfad));
            File.Move(pfad, ziel);
            ListeEntfernen(pfad);
            _verlauf.Add((ziel, pfad));
            Geloescht++; Letzte = ziel;
            Plugin.Log.LogInfo($"[o_save_recyclebin] to recycle bin: {pfad} → {ziel}");
            return ziel;
        }

        internal static string Zurueckholen()
        {
            while (_verlauf.Count > 0)
            {
                var (ziel, original) = _verlauf[_verlauf.Count - 1];
                _verlauf.RemoveAt(_verlauf.Count - 1);
                if (!File.Exists(ziel)) continue;
                string neu = original;
                if (File.Exists(neu))
                    neu = Path.Combine(Path.GetDirectoryName(original), Path.GetFileNameWithoutExtension(original) + " (wiederhergestellt)" + Path.GetExtension(original));
                for (int n = 2; File.Exists(neu); n++)
                    neu = Path.Combine(Path.GetDirectoryName(original), Path.GetFileNameWithoutExtension(original) + " (wiederhergestellt " + n + ")" + Path.GetExtension(original));
                File.Move(ziel, neu);
                ListeEintragen(neu);
                Zurueck++; Letzte = neu;
                Plugin.Log.LogInfo($"[o_save_recyclebin] restored: {ziel} → {neu}");
                return neu;
            }
            return "";
        }

        // Der Dateiwächter des Spiels meldet das Verschieben in den Unterordner als Umbenennung und trägt die Datei unter dem
        // neuen Pfad wieder ein (K1 REC2) → Einträge selbst pflegen: alle FileHeader-Listen des MapFileManagers durchsuchen.
        private static void ListeEntfernen(string pfad)
        {
            var mfm = MapFileManager.Instance;
            if (mfm == null) return;
            string name = Path.GetFileName(pfad);
            foreach (var f in typeof(MapFileManager).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (!(f.GetValue(mfm) is Dictionary<string, FileHeader> d)) continue;
                lock (d)
                {
                    var weg = d.Where(kv => string.Equals(Path.GetFileName(kv.Key), name, StringComparison.OrdinalIgnoreCase)
                                         || kv.Key.Replace('/', Path.DirectorySeparatorChar).IndexOf(Path.DirectorySeparatorChar + Ordner.ToLowerInvariant() + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0)
                               .Select(kv => kv.Key).ToList();
                    foreach (var k in weg) d.Remove(k);
                }
            }
        }

        private static void ListeEintragen(string pfad)
        {
            var mfm = MapFileManager.Instance;
            if (mfm == null) return;
            string ext = Path.GetExtension(pfad).ToLowerInvariant();
            string m = ext == ".sav" || ext == ".msv" ? "UpdateUserSave" : ext == ".map" ? "UpdateUserMap" : null;
            if (m == null) return;
            ListeEntfernen(pfad);
            AccessTools.Method(typeof(MapFileManager), m)?.Invoke(mfm, new object[] { pfad.ToLowerInvariant(), pfad });
        }

        // beim Start: alte Papierkorb-Dateien endgültig löschen
        internal static void Aufraeumen(IEnumerable<string> ordner)
        {
            if (_tage == null || _tage.Value <= 0) return;
            foreach (string o in ordner)
            {
                string dir = Path.Combine(o, Ordner);
                if (!Directory.Exists(dir)) continue;
                // Alter = Löschzeit aus dem Namen (Wegwerfen: JJMMTT_HHMMSS_…). Nicht die Schreibzeit der Datei: die bleibt beim Verschieben
                // die alte, eine lange nicht geänderte Karte wäre sonst gleich beim nächsten Start weg. Dateien ohne Stempel bleiben liegen.
                foreach (var f in new DirectoryInfo(dir).GetFiles())
                {
                    var m = System.Text.RegularExpressions.Regex.Match(f.Name, "^([0-9]{6}_[0-9]{6})(-[0-9]+)?_");
                    if (!m.Success || !DateTime.TryParseExact(m.Groups[1].Value, "yyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var weg)) continue;
                    if (weg >= DateTime.Now.AddDays(-_tage.Value)) continue;
                    try { f.Delete(); Plugin.Log.LogInfo("[o_save_recyclebin] permanently deleted (older than " + _tage.Value + " Tage): " + f.Name); } catch { }
                }
            }
        }
    }
}
