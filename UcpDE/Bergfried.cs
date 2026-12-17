// o_player_keep_rotation – Spieler-Bergfried wird wie der KI-Bergfried gedreht (Lagerfeuer/Anbauten zur Kartenmitte bzw. nach außen).
// Idee wie ucp2-legacy „o_stop_player_keep_rotation“; eigene Umsetzung nach daten\261209_RE_Arbeiter_Lord_Bergfried_Alt.md (3):
// Die Baufunktion 0x6D580 hat ein Richtungsargument; die KI bekommt die Richtung zur Kartenmitte (0x77C0 → & 0xFFFE, 2↔6),
// der Spieler beim Spielstart fest 0xF (ungedreht, 0x95B2C). SE-Ereignis OnBuildStructure (Pre): Bergfried-Mapper 60–64,
// Richtung 0xF, menschlicher Spieler, erste Takte der Mission (Takt ≤ 40; der Editor setzt Bergfriede nicht über diesen Startweg) → Richtung wie bei der KI setzen.
// Post: steht danach kein Bergfried des Spielers an (x, y) (gedrehte Grundfläche abgelehnt), einmal mit 0xF nachbauen.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;

namespace UcpDE
{
    internal static unsafe class Bergfried
    {
        internal static int Gedreht, Rueckfall;
        internal static int LetzteRichtung = -1;
        private const long TAKT = 0x3665F58, KI = 0x8574C44;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long BauFn(IntPtr karte, int p, int x, int y, short mapper, int groesse, int richtung, byte frei);
        private static BauFn _bau;
        private static byte* _b;
        private static bool _aktiv, _fehler, _imRueckfall;
        private static int _px, _py, _pp;

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);

        internal static void Starten(ConfigFile cfg)
        {
            BuildingR3EventHooks.OnBuildStructure.Observable.Subscribe(Ereignis);
            Plugin.Log.LogInfo("[o_player_keep_rotation] active.");
        }

        // Richtung von (x, y) zum Punkt (cx, cy) wie 0x77C0, danach wie die KI (& 0xFFFE, 2 ↔ 6)
        internal static int Richtung(int x, int y, int cx = 0x190, int cy = 0x190)
        {
            int dx = x - cx, dy = y - cy, ax = Math.Abs(dx), ay = Math.Abs(dy), r;
            if (dx == 0 && dy == 0) return 0xF;
            if (ax > 2 * ay) r = x <= cx ? 2 : 6;
            else if (ay > 2 * ax) r = y <= cy ? 4 : 0;
            else if (y > cy) r = x <= cx ? 1 : 7;
            else r = x <= cx ? 3 : 5;
            r &= 0xFFFE;
            if (r == 2) r = 6; else if (r == 6) r = 2;
            return r;
        }

        private static void Ereignis(BuildStructureEventArgs e)
        {
            try
            {
                int m = (int)e.Mappers;
                if (m < 60 || m > 64 || _imRueckfall) return;
                if (_b == null)
                {
                    _b = (byte*)GetModuleHandleW("CrusaderDE.dll");
                    if (_b == null) return;
                    _bau = (BauFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x6D580), typeof(BauFn));
                }
                if (e.Phase == EventHookPhase.Pre)
                {
                    _aktiv = false;
                    if (e.Unknown1 != 0xF || e.PlayerId < 1 || e.PlayerId > 8) return;
                    if (*(int*)(_b + KI + e.PlayerId * 4) > 0) return;                       // KI dreht selbst
                    int takt = *(int*)(_b + TAKT);
                    if (takt > 40 || takt < -1) { Plugin.Log.LogInfo($"[o_player_keep_rotation] Player {e.PlayerId}: tick {takt} - not during game setup, unrotated."); return; }   // nur beim Spielaufbau
                    int r = Richtung(e.TileX, e.TileY);
                    if (r == 0xF) return;
                    e.Unknown1 = r;
                    _aktiv = true; _px = e.TileX; _py = e.TileY; _pp = e.PlayerId;
                    LetzteRichtung = r; Gedreht++;
                    Plugin.Log.LogInfo($"[o_player_keep_rotation] Player {e.PlayerId}: keep at {e.TileX},{e.TileY} with direction {r}.");
                }
                else if (_aktiv)
                {
                    _aktiv = false;
                    if (BergfriedDa(_pp, _px, _py)) return;
                    _imRueckfall = true;
                    try { _bau(new IntPtr(_b + 0x405EDB0), _pp, _px, _py, (short)m, e.BuildingScaleUnknown, 0xF, (byte)(e.IsFree ? 1 : 0)); }
                    finally { _imRueckfall = false; }
                    Rueckfall++; LetzteRichtung = 0xF;
                    Plugin.Log.LogWarning($"[o_player_keep_rotation] rotated keep rejected - built unrotated (player {_pp}).");
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_player_keep_rotation] " + ex); } }
        }

        // steht ein Bergfried (Typ 40–44) des Spielers im Umkreis von 6 Kacheln um (x, y)?
        internal static bool BergfriedDa(int p, int x, int y)
        {
            byte* bs = _b + 0x64CCBB0;
            int n = Math.Min(*(int*)(bs + 0x50), 20000);
            for (int i = 1; i < n; i++)
            {
                byte* g = bs + (long)i * 0x32C;
                int t = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) == 0 || *(short*)(g + 0x132) != p || t < 40 || t > 44) continue;
                if (Math.Abs(*(short*)(g + 0x14A) - x) <= 6 && Math.Abs(*(short*)(g + 0x14C) - y) <= 6) return true;
            }
            return false;
        }
    }
}
