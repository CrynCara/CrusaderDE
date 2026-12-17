// o_wall_paths und o_crenel_walkable – Wege auf und an Mauern.
// Idee wie UCP3 „Smarter Walls“ (nur README gelesen), eigene Umsetzung. 0xD86F0(PF, y, Kachel) rechnet je Kachel das Richtungsbyte 0x51890D0
// („Schritt erlaubt“, Bit d = Richtung N, NO, O, SO, S, SW, W, NW). Hook 0xD8CA4 (Datenblock WEGEFN) kurz vor dem Schreiben ruft Kanten(Kachel, Bits).
//  – TurmEinbahn: eine bodennahe Kachel mit Turm-Merker 0x10000000 führt in Vanilla über den Höhenvergleich auf den Boden, der Boden nie zurück
//    (0xD8965). Fehlgeschlagene Wege lassen das Spiel das ganze Wegnetz neu bauen. Jetzt führt sie nur noch zu Turm/Mauer.
//  – ZinneNichtInTurm: kein Schritt zwischen Zinne (0x200) und Turm/Bergfried/Torhaus.
//  – DiagonalFest: von einer Treppe schräg auf den Boden, wenn der Boden umgekehrt auf die Treppe darf (Mauern daneben höchstens 16 hoch).
//  – o_crenel_walkable: 0xD8870 (Kachel) und 0xD8A03 (Nachbar) sperren die erhöhte Zinne 0x400000 nicht mehr; sie zählt als Mauer, solange sie
//    (mit ZinneNurAnMauer) eine begehbare Mauerkachel berührt. Wer auf ihr stehen bleibt, läuft nach WarteSekunden auf die nächste Mauerkachel.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Mauerwege
    {
        internal static int TurmGesperrt, ZinneGesperrt, Diagonal, Geschlossen, Weggeschickt;   // für den Test
        private const long FLAGS = 0x48F71B0, HOEHE = 0x4DDD350, SCHADEN = 0x5001730, WEG = 0x51890D0, NACHBAR = 0x405EDB0, KY = 0x3AAE2A4, EIN = 0x67E8400, GEBIET = 0x50EC690;
        private const int TURM = 0x10000000, ERHOEHT = 0x400000, ZINNE = 0x200, TREPPE = 0x800, MAUER = 0x100;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int KantenFn(int t, int bits);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ZielFn(IntPtr einheiten, int i, int x, int y, int null5);
        private static KantenFn _fn;
        private static ZielFn _ziel;
        private static byte* _b;
        private static bool _fehler, _einbahn, _turm, _diag, _begehbar, _nurAnMauer;
        private static ConfigEntry<int> _warte;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _einbahn = cfg.Bind("WallPaths", "NoTowerOneWay", true, "o_wall_paths: ground-level tiles with a tower marker lead only to towers and walls (no one-way paths).").Value;
            _turm = cfg.Bind("WallPaths", "NoCrenelToTower", true, "o_wall_paths: from a crenel there is no direct way into a tower, keep or gatehouse (and vice versa).").Value;
            _diag = cfg.Bind("WallPaths", "NoDiagonalStuck", true, "o_wall_paths: units do not get stuck at the corner of two low, diagonal walls at a stairs.").Value;
            _nurAnMauer = cfg.Bind("WallPaths", "CrenelOnlyAtWall", true, "o_wall_paths with o_crenel_walkable: the raised crenel is walkable only while it touches a walkable wall tile.").Value;
            _fn = Kanten;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
            Plugin.Log.LogInfo("[o_wall_paths] active.");
        }

        internal static void StartenBegehbar(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _begehbar = true;
            _warte = cfg.Bind("WallPaths", "WaitSeconds", 10, "o_crenel_walkable: a unit may stand on a raised crenel for this long, then it moves to the next wall tile.");
            _ziel = (ZielFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x196280), typeof(ZielFn));
            SimTakt.Anmelden("mauerwege", Takt, "o_crenel_walkable");
            Plugin.Log.LogInfo("[o_crenel_walkable] active.");
        }

        private static int Fl(int t) => *(int*)(_b + FLAGS + (long)t * 4);
        private static int Nachbar(int t, int y, int d) { int n = t + *(int*)(_b + NACHBAR + y * 32 + d * 4); return (uint)n < 0x4E520 ? n : -1; }

        // erhöhte Zinne berührt eine Mauerkachel, auf der man noch gehen kann (kein Turm, nicht selbst erhöht, Schaden ≤ 0x14 wie 0xD8943)
        private static bool Angebunden(int t)
        {
            int y = *(short*)(_b + KY + (long)t * 2);
            for (int d = 0; d < 8; d++)
            {
                int n = Nachbar(t, y, d);
                if (n >= 0 && (Fl(n) & (TURM | ERHOEHT | MAUER)) == MAUER && _b[SCHADEN + n] <= 0x14) return true;
            }
            return false;
        }

        private static bool Zu(int t) => _begehbar && _nurAnMauer && (Fl(t) & (ERHOEHT | TURM)) == ERHOEHT && !Angebunden(t);

        private static bool Boden(int f) => (f & (0x800000 | TURM | TREPPE | ERHOEHT | MAUER)) == 0 && (f & 0x402) != 0x402 && ((f & 0x200002) != 0 || (f & 0x4A5014B1) == 0);

        private static int Kanten(int t, int bits)
        {
            try
            {
                if ((uint)t >= 0x4E520) return bits;
                int f = Fl(t);
                if ((f & (TURM | TREPPE | ZINNE | MAUER)) == 0) return bits;
                int y = *(short*)(_b + KY + (long)t * 2);
                bool turm = (f & TURM) != 0, erhoeht = !turm && (f & ERHOEHT) != 0;
                if (erhoeht && Zu(t)) { if (bits != 0) Geschlossen++; bits = 0; }
                for (int d = 0; d < 8; d++)
                {
                    int bit = 1 << d, n = Nachbar(t, y, d);
                    if (n < 0) continue;
                    int nf = Fl(n);
                    if ((bits & bit) != 0)
                    {
                        if (turm && _einbahn && (nf & (TURM | MAUER)) == 0) { bits &= ~bit; TurmGesperrt++; }
                        else if (_turm && (turm ? (nf & (TURM | ZINNE)) == ZINNE : (f & ZINNE) != 0 && (nf & TURM) != 0)) { bits &= ~bit; ZinneGesperrt++; }
                        else if (Zu(n)) bits &= ~bit;
                    }
                    else if (_diag && (d & 1) != 0 && !turm && (f & TREPPE) != 0 && _b[SCHADEN + t] <= 0x14 && Boden(nf) && Nahe(t, n))
                    {
                        int a = Nachbar(t, y, d - 1), b = Nachbar(t, y, (d + 1) & 7);
                        if (a >= 0 && b >= 0 && Mauer(a) && Mauer(b) && (Nahe(a, n) || Nahe(b, n))) { bits |= bit; Diagonal++; }
                    }
                }
                // Anbindung der erhöhten Zinne kann sich ändern, ohne dass ihre übrigen Nachbarn neu gerechnet werden (0xD90D0 rechnet nur 3×3):
                // deren Gegenrichtung hier mitführen
                if (erhoeht && _begehbar && _nurAnMauer)
                    for (int d = 0; d < 8; d++)
                    {
                        int n = Nachbar(t, y, d);
                        if (n < 0) continue;
                        byte gegen = (byte)(1 << (d ^ 4));
                        if ((bits & (1 << d)) == 0) { if ((Fl(n) & (MAUER | TREPPE)) != 0) _b[WEG + n] &= (byte)~gegen; }
                        else if ((Fl(n) & (MAUER | TURM)) == MAUER && *(short*)(_b + 0x4B6AA50 + (long)n * 2) == 0 && !Zu(n)) _b[WEG + n] |= gegen;
                    }
                return bits;
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_wall_paths] " + ex); } return bits; }
        }

        private static bool Mauer(int t) => (Fl(t) & (MAUER | TREPPE | TURM)) == MAUER;
        private static bool Nahe(int a, int b) => Math.Abs(_b[HOEHE + a] - _b[HOEHE + b]) <= 16;

        // ------------------------------------------------------------ niemand bleibt auf einer erhöhten Zinne stehen
        private static readonly Dictionary<int, (int uid, int t, int seit)> _steht = new Dictionary<int, (int uid, int t, int seit)>();
        private static int _letzter;

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzter) _steht.Clear();
                _letzter = takt;
                if (takt % 20 != 0) return;
                int n = Math.Min(*(int*)(_b + EIN), 0x4000), frist = Math.Max(0, _warte.Value) * 40;
                for (int i = 1; i < n; i++)
                {
                    byte* u = _b + EIN + (long)i * 0x490;
                    int t = *(int*)(u + 0x72C);
                    // nur Einheiten im Ruhezustand (0–2) auf einer erhöhten Zinne
                    if (*(short*)(u + 0x6E4) != 2 || *(short*)(u + 0x8F8) != 0 || (uint)t >= 0x4E520 || (Fl(t) & (ERHOEHT | TURM)) != ERHOEHT || (ushort)*(short*)(u + 0x918) > 2)
                    {
                        if (_steht.Count > 0) _steht.Remove(i);
                        continue;
                    }
                    int uid = *(int*)(u + 0x6F0);
                    if (!_steht.TryGetValue(i, out var s) || s.uid != uid || s.t != t) { _steht[i] = (uid, t, takt); continue; }
                    if (takt - s.seit < frist) continue;
                    _steht[i] = (uid, t, takt);
                    int x0 = *(short*)(u + 0x71C), y0 = *(short*)(u + 0x71E);
                    short gebiet = *(short*)(_b + GEBIET + (long)t * 2);
                    for (int r = 1, fertig = 0; r <= 6 && fertig == 0; r++)
                        for (int dy = -r; dy <= r && fertig == 0; dy++)
                            for (int dx = -r; dx <= r && fertig == 0; dx++)
                            {
                                int x = x0 + dx, y = y0 + dy;
                                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r || (uint)x >= 800 || (uint)y >= 800 || _b[0x3A11EA4 + y * 800 + x] == 0) continue;
                                int z = *(int*)(_b + 0x402FF2C + y * 12) + x;
                                if ((Fl(z) & (TURM | ERHOEHT | MAUER)) != MAUER || _b[SCHADEN + z] > 0x14 || *(short*)(_b + GEBIET + (long)z * 2) != gebiet || *(short*)(_b + 0x4C559B0 + (long)z * 2) != 0) continue;
                                fertig = 1;
                                // wie das Spiel beim Auseinandergehen (0x181890): Laufziel setzen, Zustand 0x65
                                if (_ziel(new IntPtr(_b + EIN), i, x, y, 0) != 0) { *(short*)(u + 0x918) = 0x65; Weggeschickt++; }
                            }
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_crenel_walkable] " + ex); } }
        }
    }
}
