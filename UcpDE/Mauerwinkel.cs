// o_wall_any_angle – Mauern in beliebigem Winkel (Bresenham statt „erst diagonal, dann gerade“): Bau, Linienprüfung, Vorschau.
// Idee wie UCP3 „Smarter Walls“ (Teil Mauern in jedem Winkel); eigene Umsetzung nach daten\261209_RE_Mauervorschau_Lagerziel.md (1.5):
// Die Bauschleife 0x6F230 geht je Kachel erst diagonal, dann gerade (0x6F854). Hook dort ruft Schritt(x, y, xE, yE, 0): passt (xE, yE)
// zur gerade gebauten Linie (Start/Ende aus SE OnBuildWall Pre, nur Mauer 0x19 und Holzwand 0x2E), liefert C# die nächste Bresenham-
// Kachel (packed x | y << 16), sonst −1 → Vanilla-Schritt. Gerade und 45°-Linien bleiben identisch.
// Stufe 2: dieselbe Schrittregel in der Linienprüfung 0x7A3B0 (Hook 0x7A82C, Modus 1) und im Vorschau-Zeichnen 0x61210 (Hook 0x61466,
// Modus 2); Start/Ende der Vorschau aus den Spielvariablen 0x60AD484…490 → Vorschau, Rot-Prüfung, Kosten und Bau zeigen dieselbe Linie.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;

namespace UcpDE
{
    internal static unsafe class Mauerwinkel
    {
        internal static int Schritte, Linien;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SchrittFn(int x, int y, int xE, int yE, int modus);
        private static SchrittFn _fn;
        private static volatile int _xA, _yA, _xE = -1, _yE = -1;
        private static bool _fehler;

        private static byte* _b;
        private const long VA = 0x60AD484, VMAPPER = 0x60AD45C;

        internal static void Starten(IntPtr basis, long fnZelle, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _fn = Schritt;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
            BuildingR3EventHooks.OnBuildWall.Observable.Subscribe(e =>
            {
                if (e.Phase != EventHookPhase.Pre) return;
                int m = (int)e.WallType;
                if (m != 0x19 && m != 0x2E) { _xE = -1; return; }
                _xA = e.TileXBegin; _yA = e.TileYBegin; _xE = e.TileXEnd; _yE = e.TileYEnd;
                Linien++;
            });
            Plugin.Log.LogInfo("[o_wall_any_angle] active (building, line check, preview).");
        }

        // auch für den Test: nächste Kachel von (x, y) auf der Bresenham-Linie A → E
        internal static (int x, int y) Naechste(int xA, int yA, int xE, int yE, int x, int y)
        {
            int dx = Math.Abs(xE - xA), dy = Math.Abs(yE - yA), sx = Math.Sign(xE - xA), sy = Math.Sign(yE - yA);
            if (dx >= dy)
            {
                int i = Math.Abs(x - xA) + 1;
                return (x + sx, yA + sy * ((2 * i * dy + dx) / (2 * dx)));
            }
            else
            {
                int i = Math.Abs(y - yA) + 1;
                return (xA + sx * ((2 * i * dx + dy) / (2 * dy)), y + sy);
            }
        }

        private static int Schritt(int x, int y, int xE, int yE, int modus)
        {
            try
            {
                if (x == xE && y == yE) return -1;
                if (Mauerfluss.Aktiv)
                {
                    int f = Mauerfluss.Schritt(x, y, xE, yE, modus);
                    if (f != Mauerfluss.KEINE) return f;
                }
                int xA, yA;
                // Vorschau (Modus 1 Linienprüfung, 2 Zeichnen): Start/Ende aus 0x60AD484/488/48C/490, Mapper 0x60AD45C
                int* v = (int*)(_b + VA);
                int vm = *(short*)(_b + VMAPPER);
                if (modus != 0 && v[2] == xE && v[3] == yE && (vm == 0x19 || vm == 0x2E)) { xA = v[0]; yA = v[1]; }
                else if (xE == _xE && yE == _yE) { xA = _xA; yA = _yA; }
                else return -1;
                var (nx, ny) = Naechste(xA, yA, xE, yE, x, y);
                if ((uint)nx >= 800 || (uint)ny >= 800) return -1;
                Schritte++;
                return (ny << 16) | nx;
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_wall_any_angle] " + ex); } return -1; }
        }
    }
}
