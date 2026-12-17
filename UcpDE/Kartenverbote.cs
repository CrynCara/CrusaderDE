// o_map_bans – die im Karteneditor gesetzten Verbote (Truppen, Waffen, Handelswaren) gelten auch im Gefecht und im Mehrspieler.
// Eigener Nachbau nach Store scenario-settings-fix (nur Beschreibung gelesen).
// DE liest die Verbote beim Laden jeder Karte in den Kartenblock 0x32C7730 (Abschnitte 0x429, 0x43D…0x440, 0x44E, 0x457…0x459, 0x471),
// übernimmt sie aber nur im Szenario-/„Karte spielen“-Weg (0x8AE80, 0x100530). Der Gefechtsaufbau 0x94350 setzt alles auf „erlaubt“
// (Waffen 0x9518E, Truppen 0x9607F, Waren 0x967FC) bzw. auf die Lobby-Vorgaben.
// Hook 0x94B15 (Aufruf des Kartenladers): Kartenblock vorher auf „erlaubt“, sonst blieben Reste der zuletzt geladenen Karte stehen.
// Hook 0x96E6E (Ende des Aufbaus; nicht bei Feldzugspfaden, [RBP+0xA8] = 0): Verbote in die Laufzeitwerte eintragen, zusätzlich zu
// denen der Lobby. Pfeilmacher/Drechsler/Schmied weichen dann von selbst aus (0xB4E9D…0xB4F1B).
// Hook 0x40B84 (KI-Rekrutierung 0x40740): die KI prüft die Truppenverbote in Vanilla nicht → verbotener Typ wird übersprungen.
// Laufzeitwerte und Kartenblock stehen im Spielstand; die KI-Tabelle wird daraus im Simulationstakt neu gebildet.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Kartenverbote
    {
        internal static int Geladen, Angewendet, VerboteZahl, KiGesperrt;
        internal static bool Testvorgabe, KiTestAus;      // nur für UcpAbnahme
        internal static string Fuellung = "", Verbote = "";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Fn();
        private static Fn _vor, _nach;
        private static byte* B, _tab;
        private static ConfigEntry<bool> _ki;
        private static bool _fehler, _testLauf;

        private const int Kaserne = 0x32C7D56, Soeldner = 0x32C7D64, Beduinen = 0x32C7D72, Waffen = 0x32C7D82, Waren = 0x32DACB4;
        private const int LKaserne = 0x37EDEFC, LSoeldner = 0x37EFA7C, LBeduinen = 0x389A0F8, LWaren = 0x37EDB58, LListe = 0x37EDF18;
        // Reihenfolge im Kartenblock: Armbrust, Bogen, Pike, Speer, Schwert, Streitkolben
        private static readonly int[] LWaffen = { 0x3666030, 0x366603C, 0x3666034, 0x3666040, 0x3666038, 0x3666044 };
        private static readonly string[] NWaffen = { "crossbow", "bow", "pike", "spear", "sword", "mace" };

        internal static void Starten(IntPtr basis, long vor, long nach, long ki, ConfigFile cfg)
        {
            B = (byte*)basis;
            _ki = cfg.Bind("MapBans", "AiRespectsBans", true, "o_map_bans: the AI also does not recruit troops that the map bans (false = player only). In multiplayer set it the same for everyone.");
            _tab = (byte*)Marshal.AllocHGlobal(128);
            for (int i = 0; i < 128; i++) _tab[i] = 0;
            _vor = Vor; _nach = Nach;
            SimTakt.Anmelden("kartenverbote", Takt, "o_map_bans");
            *(long*)ki = (long)_tab;
            *(long*)nach = Marshal.GetFunctionPointerForDelegate(_nach).ToInt64();
            *(long*)vor = Marshal.GetFunctionPointerForDelegate(_vor).ToInt64();
        }

        private static short* W(int rva) => (short*)(B + rva);
        private static int* D(int rva) => (int*)(B + rva);

        private static void Vor()
        {
            try
            {
                short v = 1;
                _testLauf = Testvorgabe;
                if (_testLauf) v = 7;      // Kennwert: zeigt, welche Abschnitte der Kartenlader wirklich füllt
                for (int i = 0; i < 7; i++) { W(Kaserne)[i] = v; W(Soeldner)[i] = v; }
                for (int i = 0; i < 8; i++) W(Beduinen)[i] = v;
                for (int i = 0; i < 6; i++) W(Waffen)[i] = v;
                for (int i = 0; i < 25; i++) D(Waren)[i] = v;
                for (int i = 0; i < 128; i++) _tab[i] = 0;
                Geladen++;
            }
            catch (Exception e) { Fehler(e); }
        }

        // Alte Karten: 42 mitgelieferte haben bei den Beduinen acht Nullen – das ist die Umstellung des Spiels, kein Verbot.
        private static bool BeduinenGueltig()
        {
            for (int i = 0; i < 8; i++) if (W(Beduinen)[i] != 0) return true;
            return false;
        }

        private static void Nach()
        {
            try
            {
                if (_testLauf)
                {
                    Fuellung = "Kaserne " + (W(Kaserne)[0] != 7) + ", Söldner " + (W(Soeldner)[0] != 7) + ", Beduinen " + (W(Beduinen)[0] != 7) + ", Waffen " + (W(Waffen)[1] != 7) + ", Waren " + (D(Waren)[17] != 7);
                    W(Kaserne)[0] = 0; W(Soeldner)[0] = 0; W(Beduinen)[0] = 0; W(Waffen)[1] = 0; W(Waffen)[3] = 0; D(Waren)[17] = 0;
                    _testLauf = Testvorgabe = false;
                }
                int n = 0; string s = ""; bool truppen = false;
                for (int i = 0; i < 7; i++)
                {
                    if (W(Kaserne)[i] == 0) { D(LKaserne)[i] = 0; n++; s += " T" + (22 + i); truppen = true; }
                    if (W(Soeldner)[i] == 0) { D(LSoeldner)[i] = 0; n++; s += " T" + (70 + i); }
                }
                if (BeduinenGueltig())
                    for (int i = 0; i < 8; i++) if (W(Beduinen)[i] == 0) { D(LBeduinen)[i] = 0; n++; s += " T" + (78 + i); }
                for (int i = 0; i < 6; i++) if (W(Waffen)[i] == 0) { *D(LWaffen[i]) = 0; n++; s += " " + NWaffen[i]; }
                for (int i = 0; i < 25; i++) if (D(Waren)[i] == 0) { D(LWaren)[i] = 0; n++; s += " W" + i; }
                if (truppen) Waffenliste();
                VerboteZahl = n; Verbote = s.Trim(); Angewendet++;
                KiTabelle();
                if (n > 0) Plugin.Log.LogInfo("[o_map_bans] " + n + " bans of the map applied: " + Verbote);
            }
            catch (Exception e) { Fehler(e); }
        }

        // Anzeigeliste der nötigen Waffen/Rüstungen wie 0x1022EF (leitet sich aus den Kasernentruppen ab)
        private static void Waffenliste()
        {
            int* t = D(LKaserne); int* l = D(LListe);
            for (int i = 0; i < 9; i++) l[i] = 0;
            if (t[0] != 0) l[0] = 1;
            if (t[1] != 0) l[1] = l[6] = 1;
            if (t[2] != 0) l[2] = 1;
            if (t[3] != 0) l[3] = l[7] = 1;
            if (t[4] != 0) l[4] = l[6] = 1;
            if (t[5] != 0) l[5] = l[7] = 1;
            if (t[6] != 0) l[5] = l[7] = l[8] = 1;
        }

        private static void Takt(int takt)
        {
            if (takt % 200 != 3) return;
            try { KiTabelle(); } catch (Exception e) { Fehler(e); }
        }

        // Nur was Karte UND Laufzeit verbieten: so bleiben reine Lobby-Verbote (gelten in Vanilla nicht für die KI) und Feldzugspfade unberührt.
        private static void KiTabelle()
        {
            bool an = _ki.Value && !KiTestAus && *D(0x3665F28) == 3;
            bool bed = BeduinenGueltig();
            for (int i = 0; i < 7; i++)
            {
                _tab[22 + i] = (byte)(an && W(Kaserne)[i] == 0 && D(LKaserne)[i] == 0 ? 1 : 0);
                _tab[70 + i] = (byte)(an && W(Soeldner)[i] == 0 && D(LSoeldner)[i] == 0 ? 1 : 0);
            }
            int n = 0;
            for (int i = 0; i < 8; i++) _tab[78 + i] = (byte)(an && bed && W(Beduinen)[i] == 0 && D(LBeduinen)[i] == 0 ? 1 : 0);
            for (int i = 0; i < 128; i++) n += _tab[i];
            KiGesperrt = n;
        }

        internal static void KiTest(bool aus) { KiTestAus = aus; KiTabelle(); }

        private static void Fehler(Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_map_bans] " + e); } }
    }
}
