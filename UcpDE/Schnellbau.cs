// o_fast_placing – linke Maustaste gedrückt halten setzt häufige Gebäude fortlaufend (Idee wie UCP2 o_fast_placing, nur Beschreibung gelesen).
// DE setzt ein Gebäude in EditorDirector.preDLLCallActions (Spielthread, je Takt) nur beim Klick (Mauszustand 1) und löscht danach den
// Mauszustand; solange gehalten wird, läuft nur noch die Vorschau (constructingOnly). Deren Ergebnis steht im Kern:
//   0x60AD45C Bauwerkzeug, 0x60AD4A0/0x60AD4A4 Kachel (Gebäudeecke), 0x60AD460 Größe, 0x60AD4AC ≠ 0 = Platz ungültig (gesetzt von 0x77E60).
// Hier: Postfix auf preDLLCallActions. Wird seit dem Klick gehalten, liegt die Vorschau mindestens eine Gebäudegröße vom zuletzt gesetzten
// Platz entfernt, ist der Platz gültig und reicht der Vorrat (0xCC420 mit „nicht melden“), wird derselbe Klick noch einmal ausgelöst.
// Der Baubefehl (Nr. 0x1C, 0x12090) prüft Kosten und Platz danach selbst noch einmal.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using UnityEngine;

namespace UcpDE
{
    internal static unsafe class Schnellbau
    {
        internal static int Gesetzt;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int KostenFn(IntPtr spieler, int werkzeug, int p, int melden);
        private static KostenFn _kosten;
        private static byte* _b;
        private static volatile bool _gehalten;
        private static volatile int _griff;          // zählt jeden neuen Klick
        private static int _letzterGriff, _x, _y, _werkzeug, _zeit;
        private static ConfigEntry<int> _pause;
        private static bool _fehler;

        // wie UCP: Tötungsgrube, Holzfäller, gute und schlechte Dinge, Mühle, Wassereimer, Bäckerei, Hütte (Pechgraben kann das Spiel selbst)
        private static readonly HashSet<int> Werkzeuge = Liste();
        private static HashSet<int> Liste()
        {
            var l = new HashSet<int> { 98, 51, 74, 342, 75, 54 };
            void Bis(int a, int z) { for (int i = a; i <= z; i++) l.Add(i); }
            Bis(160, 171); Bis(175, 177);              // Gärten, Maibaum, Galgen, Pranger
            Bis(265, 268); Bis(301, 322);              // Teiche, Jauchegruben bis Schreine (mit Zwinger)
            Bis(324, 328); Bis(444, 455);              // Tanzbär, Teiche
            return l;
        }

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _kosten = (KostenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xCC420), typeof(KostenFn));
            _pause = cfg.Bind("FastPlacing", "PauseMs", 100, new ConfigDescription("o_fast_placing: minimum time between two buildings in milliseconds.", new AcceptableValueRange<int>(25, 2000)));
            var h = new Harmony("xcara.ucpde.schnellbau");
            h.Patch(AccessTools.Method(typeof(EditorDirector), "Update"), postfix: new HarmonyMethod(typeof(Schnellbau), nameof(Maus)));
            h.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.preDLLCallActions)), postfix: new HarmonyMethod(typeof(Schnellbau), nameof(Takt)));
        }

        // Unity-Thread: Input ist nur hier lesbar
        private static void Maus(EditorDirector __instance)
        {
            if (!Input.GetMouseButton(0)) { _gehalten = false; return; }
            if (Input.GetMouseButtonDown(0)) { _gehalten = !__instance.overUI() && MainControls.instance.CurrentAction == 5; if (_gehalten) _griff++; }
        }

        // Spielthread
        private static void Takt(EditorDirector __instance, int mouseOverX, int mouseOverY)
        {
            if (!_gehalten) return;
            try
            {
                int w = *(int*)(_b + 0x60AD45C);
                if (MainControls.instance.CurrentAction != 5 || !Werkzeuge.Contains(w) || Director.instance.Paused || __instance.overUI()) return;
                // Mauskachel wie beim Klick; 0x60AD4A0 trägt schon den Versatz zur Gebäudemitte, der Baubefehl würde ihn ein zweites Mal abziehen
                int x = mouseOverX, y = mouseOverY, jetzt = Environment.TickCount;
                if (x < 0 || y < 0) return;
                if (_letzterGriff != _griff || _werkzeug != w) { _letzterGriff = _griff; _werkzeug = w; _x = x; _y = y; _zeit = jetzt; return; }   // Platz des Klicks
                if (Math.Max(Math.Abs(x - _x), Math.Abs(y - _y)) < Math.Max(1, *(int*)(_b + 0x60AD460)) || unchecked(jetzt - _zeit) < _pause.Value) return;
                if (*(int*)(_b + 0x60AD4AC) != 0) return;
                int p = __instance.ActivePlayerID;
                if (_kosten(new IntPtr(_b + 0x366C210), w, p, 0) == 0) return;
                _x = x; _y = y; _zeit = jetzt; Gesetzt++;
                EngineInterface.PlaceMapperItem(MainControls.instance.CurrentSubAction, x, y, 0, p, !MainViewModel.Instance.IsMapEditorMode, false, 1);
            }
            catch (Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_fast_placing] " + e); } }
        }
    }
}
