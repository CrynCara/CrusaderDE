// o_crenel_heights – eine neue Zinne passt zur Mauer daneben.
// Idee wie UCP3 „Smarter Walls“ (nur README gelesen), eigene Umsetzung. Vanilla (0x6F4B7 im Mauerziehen 0x6F230): Grundhöhe der eigenen Kachel + 0x62
// (bzw. + 0x44, wenn 0x5C0E0 nur niedrige Nachbarn findet). Am Hang steht die Zinne dann höher oder tiefer als die Mauer.
// Hook 0x6F4E7 (Datenblock ZINNEFN): Hoehe(Kachel, x, y, Standard) → Zuschlag auf die Kachelhöhe. Vier gerade Nachbarn:
//  1. Treppe daneben: die niedrigste Stufe entscheidet – ab 0x28 über ihrem Boden (die drei obersten Stufen) hohe Zinne, sonst niedrige.
//  2. Mauer daneben: 8 über der höchsten (beschädigte: Höhe + Schaden).
//  3. nur Zinnen daneben: so hoch wie die höchste. Im Karteneditor und ohne Nachbarn: Vanilla.
using System;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class Zinnenhoehe
    {
        internal static int Angepasst;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int HoeheFn(int t, int x, int y, int standard);
        private static HoeheFn _fn;
        private static byte* _b;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, long fnZelle)
        {
            _b = (byte*)basis;
            _fn = Hoehe;
            *(long*)fnZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
            Plugin.Log.LogInfo("[o_crenel_heights] active.");
        }

        // −1 = Vanilla; sonst Bits 0–7 Zuschlag, Bit 16 gesetzt = Merker „niedrig“ aus Bit 8
        private static int Hoehe(int t, int x, int y, int standard)
        {
            try
            {
                if (*(int*)(_b + 0x3665F28) == 1 || (uint)t >= 0x4E520) return -1;
                int jetzt = _b[0x4DDD350 + t], treppe = -1, mauer = -1, zinne = -1;
                for (int d = 0; d < 8; d += 2)
                {
                    int n = t + *(int*)(_b + 0x405EDB0 + y * 32 + d * 4);
                    if ((uint)n >= 0x4E520) continue;
                    int f = *(int*)(_b + 0x48F71B0 + (long)n * 4);
                    if ((f & 0x10000502) != 0x100) continue;   // keine Mauer, oder Turm/Gebäude/Lager
                    int h = _b[0x4DDD350 + n] + _b[0x5001730 + n];
                    if ((f & 0x800) != 0) { int stufe = h - _b[0x4E2B870 + n]; if (treppe < 0 || stufe < treppe) treppe = stufe; }
                    else if ((f & 0x200) != 0) zinne = Math.Max(zinne, h);
                    else mauer = Math.Max(mauer, h);
                }
                if (treppe >= 0) { Angepasst++; return treppe >= 0x28 ? 0x10062 : 0x10144; }
                int ziel = mauer >= 0 ? mauer + 8 : zinne;
                if (ziel < 0) return -1;
                int zu = Math.Min(255, ziel) - jetzt;
                if (zu < 0x10 || zu == standard) return -1;      // Kachel liegt selbst fast so hoch → Vanilla
                Angepasst++;
                return zu;
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_crenel_heights] " + ex); } return -1; }
        }
    }
}
