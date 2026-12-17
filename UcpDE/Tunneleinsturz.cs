// o_tunnel_collapse_damage – ein Tunnel-Einsturz schadet, statt das Ziel zu löschen.
// Idee wie UCP3 „Improved Tunnelers“ (Monsterfish_), eigene Umsetzung nach der Beschreibung und der DE-Recherche
// daten\261208_RE_Tunnel2.md: Der Tunnelgräber (Funktion 0x12E400) löscht im Einsturz-Zustand 4 ab Zähler 0x41 sein Ziel
// sofort – Gebäude über 0xC4290, Mauerkachel über 0x71FE0. Hook an 0x12F07B (patches.json): ist der Zeiger im Datenblock
// TUNNELFN gesetzt, ruft die Höhle Einsturz() und springt danach zu 0x12F0B9 (Tunnelweg einstürzen, Eingang löschen,
// Tunnelgräber tot – unverändert). Einsturz() wendet auf die Kachel den Schadensweg des Spiels an:
// 0x7EB00(Karte 0x405EDB0, Kachel, x, y, [Tunnel] Einsturzschaden, 0, Besitzer, 0, 0) – Torhäuser fallen samt Partnerteil,
// Türme werden zu Ruinen, Mauern sinken um den Schaden.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Tunneleinsturz
    {
        internal static int Einstuerze;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RueckrufFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SchadenFn(IntPtr karte, int kachel, int x, int y, int schaden, int sonder, int spieler, int art, int einheit);
        private static byte* _b;
        private static RueckrufFn _rueckruf;
        private static SchadenFn _schaden;
        private static ConfigEntry<int> _menge;
        private static ConfigEntry<bool> _loggen;
        private static bool _fehler;
        private static int _zeilen;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _menge = cfg.Bind("Tunnels", "CollapseDamage", 2500, "Damage a collapsing tunnel does to a wall/building (2500 ≈ everything falls; the large gatehouse has 2000 HP).");
            _loggen = cfg.Bind("Tunnels", "CollapseLog", false, "Write collapses to the log (max 200 lines).");
            _schaden = (SchadenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x7EB00), typeof(SchadenFn));
            _rueckruf = Einsturz;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_rueckruf).ToInt64();
            Plugin.Log.LogInfo("[o_tunnel_collapse_damage] tunnel collapse via the game's damage path active.");
        }

        private static void Einsturz()
        {
            try
            {
                int nr = *(int*)(_b + 0x9302C4);   // aktuelle Einheit
                byte* e = _b + 0x67E8400 + (long)nr * 0x490;
                int kachel = *(int*)(e + 0x72C);
                int x = *(short*)(e + 0x71C), y = *(short*)(e + 0x71E), besitzer = *(short*)(e + 0x6EE);
                int g = kachel > 0 ? *(short*)(_b + 0x4B6AA50 + (long)kachel * 2) : 0;
                int hpVor = g > 0 ? *(short*)(_b + 0x64CCBB0 + (long)g * 0x32C + 0x168) : -1;
                int typ = g > 0 ? *(short*)(_b + 0x64CCBB0 + (long)g * 0x32C + 0x12E) : 0;
                if (kachel > 0) _schaden(new IntPtr(_b + 0x405EDB0), kachel, x, y, Math.Max(1, _menge.Value), 0, besitzer, 0, 0);
                Einstuerze++;
                if (_loggen.Value && _zeilen < 200)
                {
                    _zeilen++;
                    int hpNach = g > 0 ? *(short*)(_b + 0x64CCBB0 + (long)g * 0x32C + 0x168) : -1;
                    int flags = kachel > 0 ? *(int*)(_b + 0x48F71B0 + (long)kachel * 4) : 0;
                    Plugin.Log.LogInfo($"[o_tunnel_collapse_damage] tunneler {nr} (player {besitzer}) at {x},{y}: " +
                        (g > 0 ? $"building {g} (type {typ}) HP {hpVor} → {hpNach}" : $"wall tile, flags afterwards 0x{flags:X}"));
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tunnel_collapse_damage] " + ex); }
            }
        }
    }
}
