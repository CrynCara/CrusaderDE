// Gemeinsame Geländehilfen für KI-Patrouille und Geräteschutz: Verteidigungskacheln der Zielburg, Ringpunkte, Erreichbarkeit.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class KiBurgring
    {
        internal const long PB = 0x379ADD0, EIN = 0x67E8400, GEB = 0x64CCBB0, TRUPP = 0x7CC6720;
        internal const int PBS = 0x583C;
        internal const int SchussWeite = 54;   // Reichweite von Bogen und Armbrust in Kacheln (gemessen)
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NavFn(IntPtr pf, int besitzer, int von, int nach, int null5);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WertFn(IntPtr a, int typ);
        private static NavFn _nav;
        private static WertFn _wert;
        internal static byte* B;
        internal static bool B_gesetzt => B != null;

        internal static void Starten(IntPtr basis)
        {
            B = (byte*)basis;
            _nav = (NavFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(B + 0xE2610), typeof(NavFn));
            _wert = (WertFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(B + 0x112540), typeof(WertFn));
        }

        internal static byte* Einheit(int i) => B + EIN + (long)i * 0x490;
        internal static byte* Trupp(int t) => B + TRUPP + (long)t * 0x688;
        internal static byte* Spieler(int p) => B + PB + (long)p * PBS;
        internal static int EinheitenZahl => Math.Min(*(int*)(B + EIN), 0x4000);
        // Trupp im Slot, wenn gültig (UID stimmt, Anführer lebt), sonst 0
        internal static int SlotTrupp(int p, int s)
        {
            int t = *(short*)(Spieler(p) + 0x48A0 + s * 2);
            if (t <= 0 || t >= 0x2800 || *(int*)(Trupp(t) + 0x34) != *(int*)(Spieler(p) + 0x4AF8 + s * 4)) return 0;
            int a = Anfuehrer(t);
            return a > 0 && *(short*)(Einheit(a) + 0x6E4) == 2 && *(short*)(Einheit(a) + 0x8F8) == 0 ? t : 0;
        }
        internal static int Anfuehrer(int t) { int a = *(short*)(Trupp(t) + 0x5A); return a > 0 && a < 0x4000 ? a : 0; }
        internal static bool IstKi(int p) => p >= 1 && p <= 8 && *(int*)(B + 0x8574C44 + p * 4) > 0;
        internal static bool IstFeind(int p, int q) => q >= 1 && q <= 8 && q != p && *(int*)(B + 0x37EDF3C + q * 4) != *(int*)(B + 0x37EDF3C + p * 4);
        internal static bool Fern(int typ) => typ == 22 || typ == 23 || typ == 70 || typ == 72 || typ == 74 || typ == 76;

        internal static int Kachel(int x, int y) => (uint)x < 800 && (uint)y < 800 && B[0x3A11EA4 + y * 800 + x] != 0 ? *(int*)(B + 0x402FF2C + y * 12) + x : 0;
        private static int Flags(int t) => *(int*)(B + 0x48F71B0 + (long)t * 4);
        internal static bool Frei(int t) => t != 0 && (Flags(t) & 0x4A5014B1) == 0 && *(short*)(B + 0x4B6AA50 + (long)t * 2) == 0;
        internal static bool Erreichbar(int p, int vonX, int vonY, int x, int y)
        {
            int a = Kachel(vonX, vonY), b = Kachel(x, y);
            if (a == 0 || b == 0) return false;
            short von = *(short*)(B + 0x50EC690 + (long)a * 2), nach = *(short*)(B + 0x50EC690 + (long)b * 2);
            return von == nach || _nav(new IntPtr(B + 0x60AD660), p, von, nach, 0) != 0;
        }

        // Mauer, Torhaus oder Turm von Spieler q auf dieser Kachel? (Felder wie SiegeTargeting.Zielobjekt)
        private static bool Verteidigung(int t, int q)
        {
            int f = Flags(t);
            if ((f & 0x100) != 0 && (f & 2) == 0 && (B[0x4E79D90 + t] & 7) + 1 == q) return true;
            if ((f & 0x10000400) == 0) return false;
            int nr = *(short*)(B + 0x4B6AA50 + (long)t * 2);
            if (nr <= 0 || nr >= *(int*)(B + GEB + 0x50)) return false;
            byte* g = B + GEB + (long)nr * 0x32C;
            int typ = *(short*)(g + 0x12E);
            return *(short*)(g + 0x12C) == 2 && *(short*)(g + 0x132) == q && ((typ >= 45 && typ <= 48) || (typ >= 74 && typ <= 78));
        }

        internal static bool Bergfried(int q, out int kx, out int ky)
        {
            kx = ky = 0;
            byte* bs = B + GEB;
            int n = Math.Min(*(int*)(bs + 0x50), 20000);
            for (int i = 1; i < n; i++)
            {
                byte* g = bs + (long)i * 0x32C;
                int typ = *(short*)(g + 0x12E);
                if (*(short*)(g + 0x12C) == 2 && *(short*)(g + 0x132) == q && typ >= 40 && typ <= 44) { kx = *(short*)(g + 0x14A); ky = *(short*)(g + 0x14C); return true; }
            }
            return false;
        }

        internal sealed class Burg
        {
            public int Takt, Kx, Ky;
            public readonly List<int> Def = new List<int>();            // x << 16 | y
            public readonly HashSet<int> Menge = new HashSet<int>();
            public readonly List<(int X, int Y, int Wert)> Schuetzen = new List<(int, int, int)>();
        }
        private static readonly Dictionary<int, Burg> _burgen = new Dictionary<int, Burg>();

        // Befestigungskacheln und Fernkämpfer darauf, 200 Takte lang gemerkt
        internal static Burg Lesen(int q, int takt)
        {
            if (_burgen.TryGetValue(q, out var alt) && takt >= alt.Takt && takt - alt.Takt < 200) return alt;
            if (!Bergfried(q, out int kx, out int ky)) return null;
            var b = new Burg { Takt = takt, Kx = kx, Ky = ky };
            for (int y = Math.Max(0, ky - 70); y <= Math.Min(799, ky + 70); y++)
                for (int x = Math.Max(0, kx - 70); x <= Math.Min(799, kx + 70); x++)
                {
                    int t = Kachel(x, y);
                    if (t != 0 && Verteidigung(t, q)) { b.Def.Add((x << 16) | y); b.Menge.Add((x << 16) | y); }
                }
            int n = EinheitenZahl;
            for (int i = 1; i < n; i++)
            {
                byte* e = Einheit(i);
                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x6EE) != q || *(short*)(e + 0x8F8) != 0 || !Fern(*(short*)(e + 0x6E6))) continue;
                int x = *(short*)(e + 0x71C), y = *(short*)(e + 0x71E);
                if (b.Menge.Contains((x << 16) | y)) b.Schuetzen.Add((x, y, Kampfwert(*(short*)(e + 0x6E6))));
            }
            _burgen[q] = b;
            return b;
        }

        internal static int Kampfwert(int typ) => _wert(new IntPtr(B), typ);

        private static int AbstandDef(Burg b, int x, int y)
        {
            if (b.Def.Count == 0) return Math.Max(Math.Abs(x - b.Kx), Math.Abs(y - b.Ky)) - 8;   // keine Befestigung: Bergfried mit 8 Kacheln Umland
            int best = int.MaxValue;
            foreach (int d in b.Def) { int a = Math.Max(Math.Abs(x - (d >> 16)), Math.Abs(y - (d & 0xFFFF))); if (a < best) best = a; }
            return best;
        }

        private static int VerteidigerWert(Burg b, int x, int y, int weite)
        {
            int sum = 0;
            foreach (var s in b.Schuetzen) if (Math.Max(Math.Abs(s.X - x), Math.Abs(s.Y - y)) <= weite) sum += s.Wert;
            return sum * 2;   // Schützen auf Mauern zählen doppelt (bis 0.21.2 vierfach: kein Trupp war je überlegen)
        }

        // Ringpunkt in Richtung k (16): erste betretbare, erreichbare Kachel hinter der äußersten Befestigung mit Abstand radius…radius+6.
        // eigenWert > 0 (DefenceDistances): weiter hinaus, bis die Gruppe die Schützen in Reichweite übertrifft oder keiner hinreicht.
        // art: 0 = unterlegen oder ungeprüft, 1 = Schützen in Reichweite, aber übertroffen, 2 = keine Schützen in Reichweite
        internal static bool Punkt(int p, Burg b, int k, int radius, int eigenWert, int vonX, int vonY, out int px, out int py, out int art)
        {
            px = py = art = 0;
            double w = k * Math.PI / 8, c = Math.Cos(w), s = Math.Sin(w);
            int aussen = 0;
            for (int r = 1; r <= 70; r++)
                if (b.Menge.Contains(((b.Kx + (int)Math.Round(c * r)) << 16) | (b.Ky + (int)Math.Round(s * r)))) aussen = r;
            int ab = -1;
            for (int r = aussen + 1; r <= aussen + radius + 70; r++)
            {
                int x = b.Kx + (int)Math.Round(c * r), y = b.Ky + (int)Math.Round(s * r);
                if (!Frei(Kachel(x, y))) continue;
                if (ab < 0)
                {
                    int d = AbstandDef(b, x, y);
                    if (d < radius || d > radius + 6 || !Erreichbar(p, vonX, vonY, x, y)) continue;
                    ab = r; px = x; py = y;
                    if (eigenWert <= 0) return true;
                }
                if (r > ab + SchussWeite + 4) break;   // bis 0.21.2 radius + 6: aus der Schussweite kam man so nie heraus
                int v = VerteidigerWert(b, x, y, SchussWeite);   // bis 0.20.0 nur radius + 6: Ringpunkte mitten im Feuer galten als sicher
                if (v != 0 && eigenWert <= v) continue;
                if (!Erreichbar(p, vonX, vonY, x, y)) continue;
                px = x; py = y; art = v == 0 ? 2 : 1;
                return true;
            }
            return ab >= 0;
        }
    }
}
