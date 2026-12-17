// Gemeinsamer Unterbau der Editor-Funktionen (o_editor_counts, o_editor_plants, o_editor_herds, o_editor_eraser, o_editor_autosave):
// ein Aufruf je Bild (Harmony-Postfix auf EditorDirector.Update – nicht Plugin.Update, weil DE Plugin-Objekte beim Start entfernen kann),
// „bin ich im Karteneditor?“, Tastenabfrage Strg+Umschalt+Taste, Pinselgröße und ein kleines Textfeld über dem Bild (IMGUI).
using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using CrusaderDE;

namespace UcpDE
{
    internal static class EditorAnzeige
    {
        internal static volatile bool ImEditor;     // auch vom Spielthread gelesen
        internal static volatile int Pinsel;        // 0 (kleinster) … 8
        private static readonly List<Action> _bild = new List<Action>();
        private static readonly List<Func<string>> _zeilen = new List<Func<string>>();
        private static bool _gepatcht, _fehler;
        private static GameObject _objekt;
        private static ConfigEntry<int> _x, _y;
        private static ConfigEntry<bool> _zeigen;
        private static string _text = "";
        private static float _naechster;

        // Unity-Thread (Awake). bild = je Bild, zeile = Text für die Anzeige (leer = nichts)
        internal static void Anmelden(ConfigFile cfg, Action bild, Func<string> zeile)
        {
            if (bild != null) _bild.Add(bild);
            if (zeile != null) _zeilen.Add(zeile);
            if (_gepatcht) return;
            _gepatcht = true;
            _zeigen = cfg.Bind("Editor", "ShowBox", true, "Show the text box in the map editor (toggle: Ctrl+Shift+I).");
            _x = cfg.Bind("Editor", "BoxX", 12, "Text box in the map editor: distance from the left screen edge (pixels).");
            _y = cfg.Bind("Editor", "BoxY", 110, "Text box in the map editor: distance from the top screen edge (pixels).");
            new Harmony("xcara.ucpde.editoranzeige").Patch(AccessTools.Method(typeof(EditorDirector), "Update"),
                postfix: new HarmonyMethod(typeof(EditorAnzeige), nameof(Bild)));
        }

        internal static bool Taste(KeyCode k)
            => (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(k);

        private static void Bild()
        {
            try
            {
                ImEditor = MainViewModel.Instance != null && MainViewModel.Instance.IsMapEditorMode && Director.instance != null && Director.instance.SimRunning;
                if (MainControls.instance != null) Pinsel = PinselNr(MainControls.instance.BrushSize);
                foreach (var a in _bild) a();     // laufen auch außerhalb des Editors (Zellen zurücksetzen)
                if (!ImEditor) { _text = ""; return; }
                if (Taste(KeyCode.I)) { _zeigen.Value = !_zeigen.Value; _naechster = 0f; }
                if (_objekt == null)
                {
                    _objekt = new GameObject("UcpDE.EditorAnzeige") { hideFlags = HideFlags.HideAndDontSave };
                    UnityEngine.Object.DontDestroyOnLoad(_objekt);
                    _objekt.AddComponent<EditorText>();
                }
                if (Time.unscaledTime < _naechster) return;
                _naechster = Time.unscaledTime + 0.3f;
                if (!_zeigen.Value) { _text = ""; return; }
                var sb = new StringBuilder();
                foreach (var z in _zeilen) { string t = z(); if (!string.IsNullOrEmpty(t)) sb.Append(sb.Length > 0 ? "\n" : "").Append(t); }
                _text = sb.ToString();
            }
            catch (Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[Editor-Anzeige] " + e); } }
        }

        private static int PinselNr(int g)
        {
            switch (g) { case 9: return 1; case 25: return 2; case 49: return 3; case 81: return 4; case 121: return 5; case 169: return 6; case 400: return 7; case 625: return 8; default: return 0; }
        }

        private sealed class EditorText : MonoBehaviour
        {
            private GUIStyle _stil;
            private void OnGUI()
            {
                if (_text.Length == 0 || Event.current.type != EventType.Repaint) return;
                if (_stil == null) _stil = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = false };
                _stil.fontSize = Math.Max(12, Screen.height / 70);
                _stil.normal.textColor = new Color(1f, 0.95f, 0.8f);
                var inhalt = new GUIContent(_text);
                Vector2 g = _stil.CalcSize(inhalt);
                var feld = new Rect(_x.Value, _y.Value, g.x + 12, g.y + 8);
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(feld, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(feld.x + 6, feld.y + 4, g.x, g.y), inhalt, _stil);
            }
        }
    }
}
