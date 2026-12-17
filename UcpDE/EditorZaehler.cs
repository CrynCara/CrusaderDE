// o_editor_counts – Karteneditor: Zähler gegen die Grenzen des Spiels.
// Idee wie UCP3 „Map Editor Improvements“ (nur Anleitung gelesen). Grenzen aus dem DE-Code:
//   Pflanzen  0x107390 (Anlegen): Plätze 1…3999 (je 0x9C ab 0x32DE440, Zustand +0x68, Art +0x6A); Spielart 1 (0x3665F28): höchstens 3400
//   Felsen    0x108700 (Takt): Plätze 1…3999 je 0x20 ab 0x32DE440+0x985CC
//   Einheiten 0x17FEF0 (Anlegen): Plätze 1…[0x3668E34]−1; Trupps/Herden 0x119C00: Plätze 1…4499 (Zustand +0x40)
//   Gebäude   4000 Plätze (SE NUM_PREALLOC_BUILDINGS)
// Nur lesen, zweimal je Sekunde neu gezählt. Anzeige über EditorAnzeige.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using UnityEngine;

namespace UcpDE
{
    internal static unsafe class EditorZaehler
    {
        internal const int Pfl = 0x32DE440, FelsAb = 0x985CC, EinhAb = 0x67E8400, TruppAb = 0x7CC6720, GebAb = 0x64CCBB0;
        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
        private static byte* _b;
        private static readonly int[] _pfl = new int[32], _einh = new int[128];
        private static readonly string[] PflName = { "", "Kastanie", "Eiche", "Kiefer", "Birke", "Strauch 1A", "Strauch 1B", "Strauch 1C", "Strauch 1D", "Strauch 1E", "Strauch 2A", "", "", "", "", "Apfelbaum", "Strauch 3A", "Strauch 3B", "Strauch 3C", "Strauch 3D" };
        private static readonly string[] PflNameEn = { "", "Chestnut", "Oak", "Pine", "Birch", "Bush 1A", "Bush 1B", "Bush 1C", "Bush 1D", "Bush 1E", "Bush 2A", "", "", "", "", "Apple tree", "Bush 3A", "Bush 3B", "Bush 3C", "Bush 3D" };
        // eChimps der Tiere, die 0x11E150 setzt (Werkzeug „Bär“ setzt Typ 47, im SE CAMEL genannt)
        private static readonly (int Typ, string Name)[] Tiere = { (44, "Hirsche"), (45, "Löwen"), (46, "Hasen"), (47, "Bären/Kamele"), (86, "Ziegen"), (87, "Hyänen"), (88, "Krokodile") };
        private static readonly string[] TiereEn = { "Deer", "Lions", "Rabbits", "Bears/Camels", "Goats", "Hyenas", "Crocodiles" };
        private static float _naechster;
        private static string _text = "";

        internal static void Starten(ConfigFile cfg)
        {
            EditorAnzeige.Anmelden(cfg, null, Text);
            Plugin.Log.LogInfo("[o_editor_counts] active (Ctrl+Shift+I hides/shows the display).");
        }

        private static bool Bereit()
        {
            if (_b == null) _b = (byte*)GetModuleHandleW("CrusaderDE.dll");
            return _b != null;
        }

        // auch für den Abnahmetest
        internal static int Pflanzen()
        {
            if (!Bereit()) return -1;
            Array.Clear(_pfl, 0, _pfl.Length);
            int n = 0;
            for (int i = 1; i < 4000; i++)
            {
                byte* v = _b + Pfl + i * 0x9C;
                if (*(short*)(v + 0x68) == 0) continue;
                n++;
                int t = *(short*)(v + 0x6A);
                if (t >= 0 && t < _pfl.Length) _pfl[t]++;
            }
            return n;
        }

        internal static int Felsen()
        {
            if (!Bereit()) return -1;
            int n = 0;
            for (int i = 1; i < 4000; i++) if (*(short*)(_b + Pfl + FelsAb + i * 0x20) != 0) n++;
            return n;
        }

        private static int Einheiten(out int grenze)
        {
            grenze = *(int*)(_b + 0x3668E34) - 1;
            Array.Clear(_einh, 0, _einh.Length);
            int n = 0, m = Math.Min(*(int*)(_b + EinhAb), 0x4000);
            for (int i = 1; i < m; i++)
            {
                byte* u = _b + EinhAb + (long)i * 0x490;
                if (*(short*)(u + 0x6E4) == 0) continue;
                n++;
                int t = *(short*)(u + 0x6E6);
                if (t >= 0 && t < _einh.Length) _einh[t]++;
            }
            return n;
        }

        private static int Trupps()
        {
            int n = 0;
            for (int i = 1; i < 4500; i++) if (*(short*)(_b + TruppAb + (long)i * 0x688 + 0x40) != 0) n++;
            return n;
        }

        private static int Gebaeude(int spieler, out int eigene)
        {
            int n = 0, m = Math.Min(*(int*)(_b + GebAb + 0x50), 4000); eigene = 0;
            for (int i = 1; i < m; i++)
            {
                byte* g = _b + GebAb + (long)i * 0x32C;
                if (*(short*)(g + 0x12C) == 0) continue;
                n++;
                if (*(short*)(g + 0x132) == spieler) eigene++;
            }
            return n;
        }

        private static string Wert(string name, int n, int grenze)
        {
            string s = name + " " + n + "/" + grenze;
            return n >= grenze * 95L / 100 ? "<color=#ff5040>" + s + "</color>" : n >= grenze * 8L / 10 ? "<color=#ffb040>" + s + "</color>" : s;
        }

        private static string Text()
        {
            if (Time.unscaledTime < _naechster) return _text;
            _naechster = Time.unscaledTime + 0.5f;
            if (!Bereit()) return "";
            int p = Pflanzen(), f = Felsen(), t = Trupps(), e = Einheiten(out int eg);
            int sp = EditorDirector.instance != null ? EditorDirector.instance.ActivePlayerID : 1;
            int g = Gebaeude(sp, out int eigene);
            int pg = *(int*)(_b + 0x3665F28) == 1 ? 3400 : 3999;
            string arten = "", tiere = "";
            for (int i = 1; i < PflName.Length; i++) if (_pfl[i] > 0 && PflName[i].Length > 0) arten += (arten.Length > 0 ? ", " : "") + (Sprache.Deutsch ? PflName[i] : PflNameEn[i]) + " " + _pfl[i];
            for (int k = 0; k < Tiere.Length; k++) { var (typ, name) = Tiere[k]; if (_einh[typ] > 0) tiere += (tiere.Length > 0 ? ", " : "") + (Sprache.Deutsch ? name : TiereEn[k]) + " " + _einh[typ]; }
            _text = Wert(Sprache.T("Plants", "Pflanzen"), p, pg) + "   " + Wert(Sprache.T("Rocks", "Felsen"), f, 3999) + "\n"
                  + Wert(Sprache.T("Units+animals", "Einheiten+Tiere"), e, eg) + "   " + Wert(Sprache.T("Herds+troops", "Herden+Trupps"), t, 4499) + "\n"
                  + Wert(Sprache.T("Buildings", "Gebäude"), g, 3999) + Sprache.T(" (player ", " (Spieler ") + sp + ": " + eigene + ")"
                  + (arten.Length > 0 ? "\n" + arten : "") + (tiere.Length > 0 ? "\n" + tiere : "");
            return _text;
        }
    }
}
