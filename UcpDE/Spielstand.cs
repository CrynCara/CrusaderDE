// Gemeinsame Ablage für UcpDE-Funktionen im Spielstand bzw. in der Karte (APIShared VersionedSaveData, Anmeldung in Awake).
// Ein Eintrag je Funktion; Inhalt = benannte UTF-8-Texte. Wird nur angemeldet, wenn die Funktion an ist: ohne sie bleibt ein
// vorhandener Eintrag der Datei unangetastet. Fehlt APIShared, gilt alles wie bisher nur für die laufende Mission.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using APIShared.Savegames;

namespace UcpDE
{
    internal static class Spielstand
    {
        /// <param name="sichern">(Kartendatei?, Dateiname) → Texte; null = nichts schreiben (vorhandener Eintrag bleibt). Läuft im Speicher-Thread.</param>
        /// <param name="laden">einmal je geladener Karte/Spielstand; leer = kein Eintrag. Läuft am Ende des Ladens, vor dem ersten Takt.</param>
        internal static void Anmelden(string funktion, string id, bool auchKarten, string[] namen,
            Func<bool, string, Dictionary<string, string>> sichern, Action<Dictionary<string, string>> laden)
        {
            try { Kern(funktion, id, auchKarten, namen, sichern, laden); }
            catch (Exception e) { Plugin.Log.LogWarning($"[{funktion}] saving to the save game not available: {e.Message}"); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Kern(string funktion, string id, bool auchKarten, string[] namen,
            Func<bool, string, Dictionary<string, string>> sichern, Action<Dictionary<string, string>> laden)
        {
            var r = new VersionedSaveDataRegistration("xcara.ucpde", id, 1, 1, namen,
                w =>
                {
                    try
                    {
                        var d = sichern(!w.IsSaveFile || w.IsMapEditorSave, w.FilePath);
                        if (d == null) return false;
                        foreach (var kv in d) w.Write(kv.Key, Encoding.UTF8.GetBytes(kv.Value));
                        return true;
                    }
                    catch (Exception e) { Plugin.Log.LogError($"[{funktion}] saving: {e}"); return false; }
                },
                l =>
                {
                    var d = new Dictionary<string, string>();
                    try
                    {
                        if (l.Status == VersionedSaveLoadStatus.Restored)
                            foreach (var kv in l.Entries) d[kv.Key] = Encoding.UTF8.GetString(kv.Value);
                        else if (l.Status != VersionedSaveLoadStatus.NoRecord && l.Status != VersionedSaveLoadStatus.OutOfScope)
                            Plugin.Log.LogWarning($"[{funktion}] save game entry not readable ({l.Status}): {l.Detail}");
                        laden(d);
                    }
                    catch (Exception e) { Plugin.Log.LogError($"[{funktion}] loading: {e}"); }
                })
            { Scope = auchKarten ? VersionedSaveScope.SaveGamesAndMaps : VersionedSaveScope.SaveGames };
            if (!VersionedSaveData.TryRegister(r, out _, out string grund)) throw new InvalidOperationException(grund);
            Plugin.Log.LogInfo($"[{funktion}] saved in the save game{(auchKarten ? " and in the map" : "")}.");
        }
    }
}
