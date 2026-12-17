// o_outpost_wall_guards – Verteidiger eines Außenpostens gehen auf Mauern, Türme und Torhäuser des Besitzers in der Nähe.
// Idee wie UCP3 „Outpost Control“ („On the walls“; nur README gelesen), eigene Umsetzung. Vanilla (0xABB90, ac293) nimmt beim Erzeugen nur
// zufällig eine erhöhte Kachel (Flag 0x10000000) in 7 Kacheln Umkreis. Hier: alle 200 Takte sucht jeder Verteidiger am Boden (8 Plätze des
// Gebäudes, zu Fuß) einmal einen freien, erreichbaren Platz in [Aussenposten] MauerUmkreis Kacheln; der Platz mit den wenigsten eigenen
// Leuten daneben gewinnt, dann der nächste. Laufbefehl wie im Spiel: Zustand 0x65 und 0x196280.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class AussenpostenMauern
    {
        internal static int Geschickt;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ZielFn(IntPtr einheiten, int einheit, int x, int y, int null5);
        private static ZielFn _ziel;
        private static ConfigEntry<int> _umkreis;
        private static readonly Dictionary<int, int> _versuche = new Dictionary<int, int>();   // Einheiten-UID
        private static int _letzter = int.MaxValue;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            KiBurgring.Starten(basis);
            _ziel = (ZielFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x196280), typeof(ZielFn));
            _umkreis = cfg.Bind("Outposts", "WallRadius", 16, new ConfigDescription("o_outpost_wall_guards: how far from the outpost the defenders look for walls and towers.", new AcceptableValueRange<int>(4, 30)));
            SimTakt.Anmelden("aussenpostenmauern", Takt, "o_outpost_wall_guards");
        }

        private static void Takt(int takt)
        {
            if (takt < _letzter) _versuche.Clear();
            _letzter = takt;
            if (takt % 200 != 57) return;
            try
            {
                byte* bs = KiBurgring.B + KiBurgring.GEB;
                int n = Math.Min(*(int*)(bs + 0x50), 20000);
                for (int i = 1; i < n; i++)
                {
                    byte* g = bs + (long)i * 0x32C;
                    int typ = *(short*)(g + 0x12E), p = *(short*)(g + 0x132);
                    if (*(short*)(g + 0x12C) == 0 || (typ != 106 && typ != 107 && typ != 2) || p < 1 || p > 8) continue;
                    Posten(g, p);
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_outpost_wall_guards] " + ex); } }
        }

        private static void Posten(byte* g, int p)
        {
            List<(int X, int Y)> frei = null;
            for (int k = 0; k < 8; k++)
            {
                int i = k < 4 ? *(short*)(g + 0x1FA + k * 2) : *(short*)(g + 0x33C + (k - 4) * 2);
                int uid = k < 4 ? *(int*)(g + 0x204 + k * 4) : *(int*)(g + 0x344 + (k - 4) * 4);
                if (i <= 0 || i >= 0x4000) continue;
                byte* e = KiBurgring.Einheit(i);
                if (*(int*)(e + 0x6F0) != uid || *(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x8F8) != 0 || *(short*)(e + 0x6EE) != p) continue;
                int t = *(short*)(e + 0x6E6);
                if (!KiTrupps.Kaempfer(t) || t == 28 || t == 74 || t == 78 || t == 83) continue;                       // beritten: bleibt unten
                int x = *(short*)(e + 0x71C), y = *(short*)(e + 0x71E);
                if ((*(short*)(e + 0x744) != x || *(short*)(e + 0x746) != y) && *(short*)(e + 0x74E) != 0 || *(short*)(e + 0x8FE) <= 0x60) continue;   // läuft noch oder Feind nahe
                if (Oben(x, y, p)) continue;
                _versuche.TryGetValue(uid, out int v);
                if (v >= 3) continue;
                if (frei == null) frei = Plaetze(g, p);
                if (frei.Count == 0) return;
                _versuche[uid] = v + 1;

                int best = -1, rang = int.MaxValue;
                for (int f = 0; f < frei.Count; f++)
                {
                    int r = Nachbarn(frei[f].X, frei[f].Y, p) * 1000 + Math.Max(Math.Abs(frei[f].X - x), Math.Abs(frei[f].Y - y));
                    if (r >= rang || !KiBurgring.Erreichbar(p, x, y, frei[f].X, frei[f].Y)) continue;
                    rang = r; best = f;
                }
                if (best < 0) continue;
                var z = frei[best];
                frei.RemoveAll(f => Math.Max(Math.Abs(f.X - z.X), Math.Abs(f.Y - z.Y)) <= 1);   // der Nächste woandershin
                *(short*)(e + 0x918) = 0x65;
                _ziel(new IntPtr(KiBurgring.B + KiBurgring.EIN), i, z.X, z.Y, 0);
                Geschickt++;
            }
        }

        // begehbare Mauerkrone (keine Zinne, keine Treppe) oder erhöhte Kachel eines Turms/Torhauses von p
        private static bool Oben(int x, int y, int p)
        {
            int t = KiBurgring.Kachel(x, y);
            if (t == 0) return false;
            int f = *(int*)(KiBurgring.B + 0x48F71B0 + (long)t * 4);
            if ((f & 0x100) != 0) return (f & 0xA02) == 0 && (KiBurgring.B[0x4E79D90 + t] & 7) + 1 == p;
            if ((f & 0x10000000) == 0) return false;
            int nr = *(short*)(KiBurgring.B + 0x4B6AA50 + (long)t * 2);
            if (nr <= 0 || nr >= *(int*)(KiBurgring.B + KiBurgring.GEB + 0x50)) return false;
            byte* g = KiBurgring.B + KiBurgring.GEB + (long)nr * 0x32C;
            int typ = *(short*)(g + 0x12E);
            return *(short*)(g + 0x12C) == 2 && *(short*)(g + 0x132) == p && ((typ >= 45 && typ <= 48) || (typ >= 74 && typ <= 78));
        }

        private static List<(int X, int Y)> Plaetze(byte* g, int p)
        {
            var l = new List<(int, int)>();
            int mx = *(short*)(g + 0x15A), my = *(short*)(g + 0x15C), r = _umkreis.Value;
            for (int y = my - r; y <= my + r; y++)
                for (int x = mx - r; x <= mx + r; x++)
                    if (Oben(x, y, p) && *(short*)(KiBurgring.B + 0x4C559B0 + (long)KiBurgring.Kachel(x, y) * 2) == 0) l.Add((x, y));
            return l;
        }

        private static int Nachbarn(int x, int y, int p)
        {
            int n = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int t = KiBurgring.Kachel(x + dx, y + dy), i = t == 0 ? 0 : *(short*)(KiBurgring.B + 0x4C559B0 + (long)t * 2);
                    if (i > 0 && i < 0x4000 && *(short*)(KiBurgring.Einheit(i) + 0x6EE) == p) n++;
                }
            return n;
        }
    }
}
