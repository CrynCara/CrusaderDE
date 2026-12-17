// o_editor_plants – Karteneditor: Baumwachstum, Apfelbaum, gefällte Bäume und Zufallsmischungen.
// Idee wie UCP3 „Map Editor Improvements“ (nur Anleitung gelesen), eigene Umsetzung über Script-Extender-Ereignisse:
//   MapEditorR3EventHooks.OnVegetationPlace (Pre/Post um die Editor-Setzfunktion 0x6E2C0) und darin
//   VegetationR3EventHooks.OnVegetationCreate (Pre um 0x107390: Pflanzenart, Einflussgröße, Wuchsstufe dürfen geändert werden).
// Wuchsstufen (0x108320): 0–3 jung → ausgewachsen, 4 ausgewachsen und vom Holzfäller gemieden (0x107EC5: Stufe ≥ 4), 5 tot, 6 tot und bald weg.
// Gefällt = Feld +0x9A = 2, Stämme +0x9C (Höchstwert je Stufe 1/2/4/9 aus 0x31DDC0), Lebenspunkte +0x96 = 0, danach wie beim
// Fällen im Spiel (0x107CF5) 0x59520(Karte, Pflanze, 1). Alle Platzprüfungen des Spiels laufen vorher unverändert.
// Tasten (nur im Editor): Strg+Umschalt+B Wuchs, +A Baumart, +S Strauchmischung.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.MapEditor;
using SHCDESE.EventAPI.Vegetation;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace UcpDE
{
    internal static unsafe class EditorPflanzen
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BereichFn(IntPtr karte, int pflanze, int modus);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
        private static readonly string[] WuchsName = { "wie Spiel", "nach Pinselgröße", "Zufall bis Pinselgröße", "gefällt", "gefällt, Zufall" };
        private static readonly string[] WuchsNameEn = { "as game", "by brush size", "random up to brush size", "felled", "felled, random" };
        private static readonly string[] ArtName = { "wie gewählt", "Apfelbaum", "Zufall (4 Arten)" };
        private static readonly string[] ArtNameEn = { "as selected", "apple tree", "random (4 kinds)" };
        private static readonly int[] StaemmeMax = { 1, 2, 4, 9 };
        private static volatile int _wuchs, _art;
        private static volatile bool _strauch, _test;
        private static volatile int _testPinsel;
        private static ConfigEntry<int> _staemme;
        private static readonly System.Random _zufall = new System.Random();
        private static byte* _b;
        private static BereichFn _bereich;
        // Zustand zwischen OnVegetationPlace Pre und Post (gleicher Thread)
        private static bool _setzt, _fehler;
        private static int _x, _y, _neu, _soll;
        internal static int Geaendert, Gefaellt;

        internal static void Starten(ConfigFile cfg)
        {
            _staemme = cfg.Bind("Editor", "FelledTrunks", 0, new ConfigDescription("o_editor_plants: trunks of a tree placed as felled (0 = as many as its size gives).", new AcceptableValueRange<int>(0, 9)));
            MapEditorR3EventHooks.OnVegetationPlace.Observable.Subscribe(Platz);
            VegetationR3EventHooks.OnVegetationCreate.Observable.Subscribe(Anlegen);
            EditorAnzeige.Anmelden(cfg, Bild, Text);
            Plugin.Log.LogInfo("[o_editor_plants] active: Ctrl+Shift+B growth, +A tree kind, +S bush mix.");
        }

        private static void Bild()
        {
            if (!EditorAnzeige.ImEditor) return;
            if (EditorAnzeige.Taste(KeyCode.B)) _wuchs = (_wuchs + 1) % WuchsName.Length;
            if (EditorAnzeige.Taste(KeyCode.A)) _art = (_art + 1) % ArtName.Length;
            if (EditorAnzeige.Taste(KeyCode.S)) _strauch = !_strauch;
        }

        private static string Text()
        {
            string s = Sprache.T("Trees [B]: ", "Bäume [B]: ") + (Sprache.Deutsch ? WuchsName[_wuchs] : WuchsNameEn[_wuchs]);
            if (_wuchs == 1) { int st = Stufe(EditorAnzeige.Pinsel); s += " (" + (st <= 2 ? Sprache.T("young ", "jung ") + (st + 1) : st == 3 ? Sprache.T("full-grown", "ausgewachsen") : st == 4 ? Sprache.T("full-grown, woodcutters avoid it", "ausgewachsen, Holzfäller meiden ihn") : st == 5 ? Sprache.T("dead", "tot") : Sprache.T("dead, vanishes soon", "tot, verschwindet bald")) + ")"; }
            return s + Sprache.T("   Kind [A]: ", "   Art [A]: ") + (Sprache.Deutsch ? ArtName[_art] : ArtNameEn[_art]) + Sprache.T("   Bushes [S]: ", "   Sträucher [S]: ") + (_strauch ? Sprache.T("mixed", "gemischt") : Sprache.T("as selected", "wie gewählt"));
        }

        // Abnahmetest: Wahl ohne Editor (wuchs < 0 beendet)
        internal static void Test(int wuchs, int art, int pinsel)
        {
            _test = wuchs >= 0; _wuchs = Math.Max(0, wuchs); _art = art; _testPinsel = pinsel; _strauch = false;
        }

        private static int Stufe(int pinsel) => pinsel <= 6 ? pinsel : 3;

        private static void Platz(VegetationPlaceEventArgs e)
        {
            try
            {
                if (e.Phase == EventHookPhase.Pre)
                {
                    _setzt = EditorAnzeige.ImEditor || _test;
                    _x = e.TileX; _y = e.TileY; _neu = 0; _soll = 0;
                    return;
                }
                bool s = _setzt; _setzt = false;
                if (s && _neu > 0 && _soll > 0) Faellen(_neu, _soll);
            }
            catch (Exception ex) { _setzt = false; Melden(ex); }
        }

        private static void Anlegen(VegetationCreateEventArgs e)
        {
            if (!_setzt || e.TileX != _x || e.TileY != _y) return;
            try
            {
                if (e.Phase != EventHookPhase.Pre) { _neu = (int)e.ReturnValue; return; }
                int t = (int)e.VegetationType;
                if (t >= 5 && t <= 9)
                {
                    if (_strauch) { e.VegetationType = (VegetationType)_zufall.Next(5, 10); Geaendert++; }
                    return;
                }
                if (t < 1 || t > 4) return;
                if (_art == 1) { e.VegetationType = VegetationType.AppleTree; Geaendert++; return; }   // Apfelbäume haben keinen Holzwuchs
                if (_art == 2) { e.VegetationType = (VegetationType)_zufall.Next(1, 5); Geaendert++; }
                int pinsel = _test ? _testPinsel : EditorAnzeige.Pinsel, stufe;
                switch (_wuchs)
                {
                    case 0: return;
                    case 1: stufe = Stufe(pinsel); break;
                    case 2: stufe = _zufall.Next(0, Math.Min(Stufe(pinsel), 3) + 1); break;
                    default:
                        stufe = Math.Max(1, Math.Min(Stufe(pinsel), 3));      // die kleinste Stufe hat kein Bild mit Stämmen
                        int max = StaemmeMax[stufe], wunsch = _staemme.Value > 0 ? Math.Min(_staemme.Value, max) : max;
                        _soll = _wuchs == 4 ? _zufall.Next(1, max + 1) : wunsch;
                        break;
                }
                e.GrowthStage = stufe;
                if (stufe <= 1) e.Unknown1 = 1;      // Einflussgröße kleiner Bäume wie 0x108280
                Geaendert++;
            }
            catch (Exception ex) { Melden(ex); }
        }

        private static void Faellen(int id, int staemme)
        {
            if (id < 1 || id >= 4000) return;
            if (_bereich == null)
            {
                _b = (byte*)GetModuleHandleW("CrusaderDE.dll");
                if (_b == null) return;
                _bereich = (BereichFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x59520), typeof(BereichFn));
            }
            byte* v = _b + EditorZaehler.Pfl + id * 0x9C;
            int t = *(short*)(v + 0x6A);
            if (t < 1 || t > 4 || *(short*)(v + 0x9A) != 0) return;
            *(short*)(v + 0x96) = 0;
            *(short*)(v + 0x40) = 0;
            *(short*)(v + 0x9C) = (short)staemme;
            *(short*)(v + 0x9A) = 2;
            _bereich(new IntPtr(_b + 0x405EDB0), id, 1);
            Gefaellt++;
        }

        private static void Melden(Exception e)
        {
            if (_fehler) return;
            _fehler = true; Plugin.Log.LogError("[o_editor_plants] " + e);
        }
    }
}
