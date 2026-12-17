// o_editor_herds – Karteneditor: Herdengröße nach der Pinselgröße (2 × Pinsel − 1: kleinster Pinsel = Einzeltier, 7. Stufe = 13).
// o_editor_eraser – Karteneditor: Radierer nimmt nur Tiere / Einheiten / Gebäude+Mauern / Pflanzen / Felsen.
// Idee wie UCP3 „Map Editor Improvements“ (nur Anleitung gelesen). Hooks in patches.json, ohne C#-Rückruf: sie lesen nur Datenzellen.
//   Herde: 0x11E415 in der Editor-Setzfunktion für Tiere 0x11E150 – dort steht die Herdengröße in EBX; Zelle HERDE ≠ 0 ersetzt sie.
//   Radierer 0x62AB0: 0x62BA3 (Pflanze/Fels auf der Kachel; ab 4000 = Fels), 0x62C6F (Anfang der Gebäude-/Mauerschleife),
//   0x62E75 (Einheit wird zum Entfernen markiert). Zelle RADMASKE: Bit 0 Pflanzen, 1 Felsen, 2 Gebäude schonen; RADTYPEN: je Einheitentyp
//   ein Bit = schonen. Außerhalb des Editors stehen alle Zellen auf 0 (= Spielverhalten).
using System;
using BepInEx.Configuration;
using UnityEngine;

namespace UcpDE
{
    internal static unsafe class EditorHerden
    {
        private static int* _zelle;
        private static bool _nachPinsel;

        // Hintergrund-Thread (Anwenden); Tasten und Anzeige: Vorbereiten (Awake)
        internal static void Starten(long zelle) => _zelle = (int*)zelle;

        internal static void Vorbereiten(ConfigFile cfg)
        {
            EditorAnzeige.Anmelden(cfg, Bild, () => _zelle == null ? "" : Sprache.T("Herd [H]: ", "Herde [H]: ") + (_nachPinsel ? (2 * EditorAnzeige.Pinsel + 1) + Sprache.T(" animal(s) (brush size)", " Tier(e) (Pinselgröße)") : Sprache.T("as game", "wie Spiel")));
            Plugin.Log.LogInfo("[o_editor_herds] Key Ctrl+Shift+H.");
        }

        private static void Bild()
        {
            if (_zelle == null) return;
            if (EditorAnzeige.ImEditor && EditorAnzeige.Taste(KeyCode.H)) _nachPinsel = !_nachPinsel;
            *_zelle = EditorAnzeige.ImEditor && _nachPinsel ? 2 * EditorAnzeige.Pinsel + 1 : 0;
        }
    }

    internal static unsafe class EditorRadierer
    {
        private static readonly string[] Namen = { "alles", "nur Tiere", "nur Einheiten", "nur Gebäude und Mauern", "nur Pflanzen", "nur Felsen" };
        private static readonly string[] NamenEn = { "all", "animals only", "units only", "buildings and walls only", "plants only", "rocks only" };
        // eChimps: Hirsch, Löwe, Hase, Bär/Kamel, Krähe, Möwe, Kuh, Hund, Huhn, Ziege, Hyäne, Krokodil
        private static readonly int[] Tiere = { 44, 45, 46, 47, 48, 49, 51, 52, 62, 86, 87, 88 };
        private static int* _maske;
        private static byte* _typen;
        private static int _modus, _gesetzt;
        private static bool _test;

        internal static void Starten(long maske, long typen) { _typen = (byte*)typen; _maske = (int*)maske; }

        internal static void Vorbereiten(ConfigFile cfg)
        {
            EditorAnzeige.Anmelden(cfg, Bild, () => _maske == null ? "" : Sprache.T("Eraser [R]: ", "Radierer [R]: ") + (_modus == 0 ? (Sprache.Deutsch ? Namen[0] : NamenEn[0]) : "<color=#ffb040>" + (Sprache.Deutsch ? Namen[_modus] : NamenEn[_modus]) + "</color>"));
            Plugin.Log.LogInfo("[o_editor_eraser] Key Ctrl+Shift+R.");
        }

        private static void Bild()
        {
            if (_maske == null || _test) return;
            if (EditorAnzeige.ImEditor && EditorAnzeige.Taste(KeyCode.R)) _modus = (_modus + 1) % Namen.Length;
            int soll = EditorAnzeige.ImEditor ? _modus : 0;
            if (soll != _gesetzt) Setzen(soll);
        }

        // Abnahmetest (modus < 0 beendet)
        internal static bool Test(int modus)
        {
            if (_maske == null) return false;
            _test = modus >= 0;
            Setzen(Math.Max(0, modus));
            return true;
        }

        private static void Setzen(int modus)
        {
            _gesetzt = modus;
            for (int t = 0; t < 512; t++)
            {
                bool tier = Array.IndexOf(Tiere, t) >= 0;
                bool schonen = modus == 1 ? !tier : modus == 2 ? tier : modus >= 3;
                if (schonen) _typen[t >> 3] |= (byte)(1 << (t & 7)); else _typen[t >> 3] &= (byte)~(1 << (t & 7));
            }
            *_maske = modus == 0 ? 0 : modus <= 2 ? 7 : modus == 3 ? 3 : modus == 4 ? 6 : 5;
        }
    }
}
