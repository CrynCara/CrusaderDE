// o_editor_tools – Karteneditor: Werkzeuge ohne Knopf per Tastenkürzel, „Karte sperren“ beim Speichern.
// Idee wie UCP3 „Map Editor Improvements“ (Teile Schaum, Strauchfarben, Schotter/Steine, Karte sperren), eigene Umsetzung nach
// daten\261208_RE_Mauern_Wege_Editor.md (7): DE hat die Werkzeuge im Code (EditorDirector.mapEditorInteraction, Mapper
// Schaum 150, Sträucher 1B–1E 131–134, Schotter 13, Steine 11), aber keine Knöpfe dafür. Hier: Strg+Umschalt+Taste im Editor
// wählt das Werkzeug wie ein Knopf. [Editor] KarteSperren setzt beim Speichern einer Karte lockMap (Harmony-Prefix
// EditorDirector.SaveSaveGameOrMap). Nur Oberfläche.
using System;
using HarmonyLib;
using BepInEx.Configuration;
using UnityEngine;
using CrusaderDE;

namespace UcpDE
{
    internal static class Editorwerkzeuge
    {
        internal static int Gewaehlt, Aufrufe;      // Aufrufe: Tastenabfragen im Editor (Abnahmetest U120)
        private static bool _an;
        private static ConfigEntry<bool> _sperren;
        private static readonly (KeyCode Taste, int Mapper, string Name)[] Werkzeuge =
        {
            (KeyCode.F, 150, "Foam"), (KeyCode.Alpha1, 131, "Bush 1B"), (KeyCode.Alpha2, 132, "Bush 1C"),
            (KeyCode.Alpha3, 133, "Bush 1D"), (KeyCode.Alpha4, 134, "Bush 1E"), (KeyCode.P, 13, "Gravel"), (KeyCode.T, 11, "Stones"),
        };

        internal static void Starten(ConfigFile cfg)
        {
            _sperren = cfg.Bind("Editor", "LockMap", false, "Lock the map when saving it in the editor (others can play it but not edit it).");
            new Harmony("xcara.ucpde.editor").Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.SaveSaveGameOrMap)),
                prefix: new HarmonyMethod(typeof(Editorwerkzeuge), nameof(SpeichernPrefix)));
            _an = true;
            EditorAnzeige.Anmelden(cfg, Update, null);     // nicht Plugin.Update: DE entfernt Plugin-Objekte beim Start
            Plugin.Log.LogInfo("[o_editor_tools] active: Ctrl+Shift+F foam, +1...4 bushes 1B-1E, +P gravel, +T stones; lock map " + _sperren.Value + ".");
        }

        // auch vom Abnahmetest aufgerufen
        internal static bool Waehlen(int mapper)
        {
            if (EditorDirector.instance == null || MainViewModel.Instance == null || !MainViewModel.Instance.IsMapEditorMode) return false;
            EditorDirector.instance.mapEditorInteraction((Enums.eMappers)mapper);
            Gewaehlt++;
            return true;
        }

        internal static void Update()
        {
            if (!_an || !EditorAnzeige.ImEditor) return;
            Aufrufe++;
            try
            {
                bool strg = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                bool umsch = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (!strg || !umsch) return;
                foreach (var w in Werkzeuge)
                    if (Input.GetKeyDown(w.Taste) && Waehlen(w.Mapper)) Plugin.Log.LogInfo("[o_editor_tools] Tool " + w.Name);
            }
            catch (Exception e) { _an = false; Plugin.Log.LogError("[o_editor_tools] " + e); }
        }

        private static void SpeichernPrefix(ref bool lockMap, bool mapSave)
        {
            if (mapSave && _sperren != null && _sperren.Value) lockMap = true;
        }
    }
}
