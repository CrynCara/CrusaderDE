// o_tunnel_stop_at_walls – kein Tunnel läuft unter einer stehenden gegnerischen Befestigung hindurch.
// Idee wie UCP3 „Improved Tunnelers“ („No tunnel passes under a standing fortification“), eigene Umsetzung nach der Beschreibung:
// Verwirft ai_tunnel_meeting einen Treffer der Zielsuche, breitet sich die Suche durch diese Kachel hindurch weiter aus – der Tunnel
// liefe dann unter der Mauer durch. C# prüft im Simulationstakt jeden grabenden Tunnel (Typ 5, Zustand 3): Steht über ihm eine
// gegnerische Mauer/ein Tor/ein Turm und liegt sein Ziel (+0x744/+0x746) mehr als [Tunnel] StoppAbstand Felder weg, stürzt er hier ein:
// stehen bleiben (0x196FD0), Weglänge +0x754 = gelaufene Schritte +0x752 (wie das Spiel bei 0x7F63C), Zustand 4 mit +0x908 = +0x9E4 = 0
// (wie 0x12EF2F). Näher am Ziel gilt: dicke Mauer, die mehrere Tunnel Kachel für Kachel nehmen.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Tunnelstopp
    {
        internal static int Gestoppt;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void StehenFn(IntPtr einheiten, int u);
        private static byte* _b;
        private static StehenFn _stehen;
        private static ConfigEntry<int> _abstand;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _abstand = cfg.Bind("Tunnels", "StopDistance", 4, new ConfigDescription("o_tunnel_stop_at_walls: if the target is at most this many tiles further, the tunnel may pass under the fortification (thick wall).", new AcceptableValueRange<int>(0, 20)));
            _stehen = (StehenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x196FD0), typeof(StehenFn));
            SimTakt.Anmelden("tunnelstopp", Takt, "o_tunnel_stop_at_walls");
        }

        private static short S(byte* p, int o) => *(short*)(p + o);
        private static int Team(int p) => *(int*)(_b + 0x37EDF3C + p * 4);

        private static bool Festung(int kachel, int spieler)
        {
            int p;
            if ((*(int*)(_b + 0x48F71B0 + (long)kachel * 4) & 0x102) == 0x100) p = (_b[0x4E79D90 + kachel] & 7) + 1;
            else
            {
                int nr = *(short*)(_b + 0x4B6AA50 + (long)kachel * 2);
                if (nr <= 0) return false;
                byte* g = _b + 0x64CCBB0 + (long)nr * 0x32C;
                int t = S(g, 0x12E);
                if (S(g, 0x12C) != 2 || !((t >= 45 && t <= 48) || (t >= 74 && t <= 78))) return false;
                p = S(g, 0x132);
            }
            return p >= 1 && p <= 8 && Team(p) != Team(spieler);
        }

        private static void Takt(int takt)
        {
            try
            {
                byte* ein = _b + 0x67E8400;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (S(e, 0x6E6) != 5 || S(e, 0x6E4) != 2 || S(e, 0x918) != 3 || S(e, 0x752) < 2) continue;
                    int p = S(e, 0x6EE), k = *(int*)(e + 0x72C);
                    if (p < 1 || p > 8 || k <= 0 || k >= 0x4E520) continue;
                    if (Math.Max(Math.Abs(S(e, 0x744) - S(e, 0x71C)), Math.Abs(S(e, 0x746) - S(e, 0x71E))) <= _abstand.Value) continue;
                    if (!Festung(k, p)) continue;
                    short schritte = S(e, 0x752);
                    _stehen(new IntPtr(ein), i);
                    *(short*)(e + 0x754) = schritte;
                    *(int*)(e + 0x908) = 0;
                    *(short*)(e + 0x9E4) = 0;
                    *(short*)(e + 0x918) = 4;
                    Gestoppt++;
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tunnel_stop_at_walls] " + ex); }
            }
        }
    }
}
