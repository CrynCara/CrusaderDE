// ai_wall_assault – Zielwahl im Mauersturm und nach der Bresche, Furten beim Entfernungsmessen; je KI über den lordjson-Block "aictactics".
// Eigener Nachbau der aic-tactics-Felder BuildingParts und CrossFords sowie „nach der Bresche gehen alle Gruppen zum Lord“ (nur Anleitung gelesen).
// Grundlage daten\261210_RE_Lager_Mauersturm_Sammeln.md (2, 3):
//   BuildingParts N: von je 6+N Zielwahlen 4 Mauern, 2 Türme/Tore, N Gebäude; findet die Suche nichts → Mauer. Aufrufe 0x122D56/0x122D60 → Wahl.
//   Mit BuildingParts gehen nach der Bresche alle Gruppen außer dem Backup zum Lord (0x3B5D9, LORDMASKE).
//   AttackWave W (ai_attackwave, UCP2 „attackwave“): dasselbe mit W = 6+N als Rundenlänge für alle KIs ohne BuildingParts; unter 6 weniger Türme.
//   CrossFords: die Entfernungsmessung dieser KI läuft über Furten (0xD9438, FURTMASKE).
using System;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class KiMauersturm
    {
        internal static readonly int[] Aufrufe = new int[3], Treffer = new int[3];   // Mauer, Turm, Gebäude
        internal static int Rueckfall, Vanilla;
        internal static int Mauer => Aufrufe[0]; internal static int Turm => Aufrufe[1]; internal static int Gebaeude => Aufrufe[2];
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WahlFn(IntPtr obj, int einheit, int verbessert);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SuchFn(IntPtr obj, int einheit);
        private static WahlFn _fn;
        private static SuchFn _mauer, _gemischt, _gebaeude;
        private static int* _lord; private static int* _furt;
        private static readonly int[] _n = new int[9], _schritt = new int[9];   // _n = Runde: 4 Mauern, dann 2 Türme, dann Gebäude; −1 = aus
        internal static bool Angriffswelle;   // ai_attackwave an: Feld AttackWave gilt
        private static bool _fehler;

        internal static void Starten(IntPtr basis, long wahlZelle, long lordZelle, long furtZelle)
        {
            KiBurgring.Starten(basis);
            SuchFn F(int rva) => (SuchFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + rva), typeof(SuchFn));
            _mauer = F(0x111620); _gemischt = F(0x111330); _gebaeude = F(0x111D90);
            _lord = (int*)lordZelle; _furt = (int*)furtZelle;
            KiTaktik.Standard("CrossFords", true, "ai_wall_assault: the AI counts fords in its distances.");
            KiTaktik.Geaendert += Lesen;
            SimTakt.Anmelden("kimauersturm", KiTaktik.Takt, "ai_wall_assault");
            _fn = Wahl;
            *(long*)wahlZelle = Marshal.GetFunctionPointerForDelegate(_fn).ToInt64();
        }

        private static void Lesen()
        {
            int lord = 0, furt = 0;
            for (int p = 1; p <= 8; p++)
            {
                _n[p] = -1; _schritt[p] = 0;
                if (KiBurgring.IstKi(p) && KiTaktik.Schalter(p, "CrossFords")) furt |= 1 << p;
                var w = KiTaktik.Block(p);
                if (Angriffswelle && KiBurgring.IstKi(p)) { _n[p] = Math.Max(1, Math.Min(KiTaktik.Zahl(p, "AttackWave"), 100)); lord |= 1 << p; }
                if (w == null) continue;
                if (w.TryGetValue("BuildingParts", out string t) && int.TryParse(t, out int n) && n >= 0) { _n[p] = 6 + Math.Min(n, 100); lord |= 1 << p; }
            }
            *_lord = lord; *_furt = furt;
        }

        private static int Wahl(IntPtr obj, int i, int verbessert)
        {
            var vanilla = verbessert != 0 ? _gemischt : _mauer;
            try
            {
                int p = i > 0 && i < 0x4000 ? *(short*)(KiBurgring.Einheit(i) + 0x6EE) : 0;
                if (p < 1 || p > 8 || _n[p] <= 0) { Vanilla++; return vanilla(obj, i); }
                int s = _schritt[p] >= _n[p] ? 0 : _schritt[p];
                _schritt[p] = s + 1;
                int art = s <= 3 ? 0 : s <= 5 ? 1 : 2;
                Aufrufe[art]++;
                int r = art == 0 ? _mauer(obj, i) : art == 1 ? TurmSuche(obj, i, p) : _gebaeude(obj, i);
                if (r != 0) { Treffer[art]++; return r; }
                if (art == 0) return 0;
                Rueckfall++;
                return _mauer(obj, i);
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_wall_assault] " + ex); } return vanilla(obj, i); }
        }

        // nächster Turm/Torhaus aus der nativen Liste (Basis 0x2EB2CC8 + p·0x177BC: Anzahl; Einträge 16 Byte: Zielkachel, Standkachel, Gewicht, belegt)
        private static int TurmSuche(IntPtr obj, int i, int p)
        {
            byte* liste = KiBurgring.B + 0x2EB2CC8 + (long)p * 0x177BC;
            int n = Math.Min(*(int*)liste, 1000), best = -1, ab = 1000, bx = 0, by = 0;
            byte* e = KiBurgring.Einheit(i);
            int ux = *(short*)(e + 0x71C), uy = *(short*)(e + 0x71E);
            for (int k = 0; k < n; k++)
            {
                int* t = (int*)(liste + 8 + k * 16);
                if (t[2] >= 0x176F || t[3] != 0 || t[1] <= 0 || t[1] >= 0x4E520) continue;
                XY(t[1], out int x, out int y);
                int d = Math.Max(Math.Abs(x - ux), Math.Abs(y - uy));
                if (d < ab) { ab = d; best = k; bx = x; by = y; }
            }
            if (best < 0) return 0;
            int* z = (int*)(liste + 8 + best * 16);
            z[3] = i;
            int* o = (int*)obj;
            o[0] = bx; o[1] = by; o[2] = z[0];
            return z[1];
        }

        private static void XY(int kachel, out int x, out int y)
        {
            y = *(short*)(KiBurgring.B + 0x3AAE2A4 + (long)kachel * 2);
            x = y >= 0 && y < 800 ? kachel - *(int*)(KiBurgring.B + 0x402FF2C + y * 12) : 0;
        }
    }
}
