// o_doors_relocate – Türen weichen aus.
// Idee wie UCP3 „Smarter Buildings“ (Teil Türen), eigene Umsetzung nach der Beschreibung und der DE-Recherche
// daten\261208_RE_Gebaeude_Torhaus.md (A2): Die Tür eines Gebäudes ist die Zugangskachel +0x15A/+0x15C. Das Spiel prüft sie
// nur beim Bau, bei Jägerhütten, Ochsenbasis, Arbeiterzuweisung und Kornspeichern (0xC90E0 „Tür prüfen und ggf. neu wählen“).
// Wird vor Häusern, Kirchen, Brunnen, Waffenkammer, Werkstätten … später etwas gebaut, bleibt die Tür zu.
// Hier (C#, Simulationstakt, je Gebäude alle 32 Takte gestaffelt): stehendes Gebäude eines Spielers aus der Liste, Tür ≠ 0,
// Türkachel gesperrt (Flags & 0x50501481, dieselbe Maske wie 0xC90E0) → 0xC90E0(0x64CCBB0, id, 1). Die Spielfunktion entscheidet
// selbst (Ausnahmen, Höhe, Erreichbarkeit) und wählt die nächste passende Randkachel. Bleibt die Tür gleich, wird das Gebäude
// 20 s lang nicht erneut geprüft.
// 09.12.2026: Arbeiter im Gebäude kommen nach dem Verlegen an der neuen Tür heraus (sonst an der alten Kachel +0x72C).
// Geprüft und verworfen (K1 U57 ESC1): Türen in einer abgeschnittenen Tasche (eigenes Wegnetz-Gebiet) – 0xC90E0 wählt dort
// keine neue Tür; dafür braucht es eine eigene Feststeck-Erkennung (Stufe B, daten±209_RE_Arbeiter_Lord_Bergfried_Alt.md).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Tueren
    {
        internal static int Verlegt, Geprueft, Abgeschnitten, Umgesetzt, Versetzt;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NavFn(IntPtr pf, int besitzer, int von, int nach, int null5);
        private static NavFn _nav;
        private static short Gebiet(int kachel) => *(short*)(_b + 0x50EC690 + (long)kachel * 2);
        private static int Kachel(int x, int y) => (uint)x < 800 && (uint)y < 800 ? *(int*)(_b + 0x402FF2C + y * 12) + x : 0;
        private static bool Erreichbar(int p, short von, short nach) => von == nach || _nav(new IntPtr(_b + 0x60AD660), p, von, nach, 0) != 0;

        // Stufe B (09.12.): Tür in einer vom eigenen Bergfried abgeschnittenen Tasche (0xE2610 „unerreichbar“) – 0xC90E0 wählt dort
        // keine neue Tür (U57). Selbst eine freie Randkachel suchen, von der der Bergfried erreichbar ist (nächste zur alten Tür).
        private static bool Tasche(int z, byte* g, int p, int tx, int ty, out int nx, out int ny)
        {
            nx = ny = 0;
            int bk = *(int*)(_b + 0x379AFB0 + p * 0x583C);
            if (bk <= 0 || bk >= 800 * 800) return false;
            short gk = Gebiet(bk), gt = Gebiet(Kachel(tx, ty));
            if (Erreichbar(p, gt, gk)) return false;
            Abgeschnitten++;
            int x0 = *(short*)(g + 0x14A), y0 = *(short*)(g + 0x14C), best = int.MaxValue;
            for (int y = y0 - 6; y <= y0 + 8; y++)
                for (int x = x0 - 6; x <= x0 + 8; x++)
                {
                    int k = Kachel(x, y);
                    if (k == 0 || *(short*)(_b + 0x4B6AA50 + (long)k * 2) != z) continue;
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int ax = x + dx, ay = y + dy, ak = Kachel(ax, ay);
                        if (ak == 0 || *(short*)(_b + 0x4B6AA50 + (long)ak * 2) != 0) continue;
                        if ((*(int*)(_b + 0x48F71B0 + (long)ak * 4) & 0x50501481) != 0) continue;
                        if (!Erreichbar(p, Gebiet(ak), gk)) continue;
                        int d = (ax - tx) * (ax - tx) + (ay - ty) * (ay - ty);
                        if (d < best) { best = d; nx = ax; ny = ay; }
                    }
                }
            return best != int.MaxValue;
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TuerFn(IntPtr gebaeude, int nr, int n);
        private static byte* _b;
        private static TuerFn _tuer;
        private static ConfigEntry<bool> _loggen, _tasche;
        private static bool _fehler, _umsetzen;
        private static int _zeilen;
        private static readonly Dictionary<int, int> _ruhe = new Dictionary<int, int>();
        private static readonly bool[] _typ = new bool[128];

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _loggen = cfg.Bind("Doors", "Log", false, "Write relocated doors to the log (max 200 lines).");
            // Hütte, Holzfäller, Eisenmine, Pechgrube, Jäger, Kasernen, Waffenkammer, Werkstätten, Kornspeicher, Steinbruch,
            // Gasthaus, Heiler, Gilden, Markt, Brunnen, Ölschmelze, Höfe, Mühle, Stall, Kirchen
            foreach (int t in new[] { 1, 3, 5, 6, 7, 8, 9, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 22, 23, 24, 25, 26, 27, 28, 30, 31, 32, 33, 34, 35, 36, 37, 38 })
                _typ[t] = true;
            _tuer = (TuerFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xC90E0), typeof(TuerFn));
            _nav = (NavFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xE2610), typeof(NavFn));
            _tasche = cfg.Bind("Doors", "Pocket", true, "Move a door in a pocket cut off from the keep (walled in) to a reachable edge tile; put stuck workers there.");
            _umsetzen = Plugin.UmsetzenDa;
            if (_umsetzen) MauerArbeiter.Basis(basis);
            else Plugin.Log.LogWarning("[o_doors_relocate] Doors out of walled-in pockets (Pocket) need a newer APIShared - this part stays off.");
            SimTakt.Anmelden("tueren", Takt, "o_doors_relocate");
        }

        // Arbeiter im Gebäude (+0x9B0 = 1) treten an ihrer gespeicherten Kachel +0x72C wieder heraus (0x196FD0 → 0x1802A0) –
        // nach dem Verlegen auf die neue Tür setzen
        private static void Drinnen(int geb, int gid, int nx, int ny)
        {
            byte* ein = _b + 0x67E8400;
            int n = Math.Min(*(int*)ein, 0x4000), kachel = *(int*)(_b + 0x402FF2C + ny * 12) + nx;
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x990) != geb || *(int*)(e + 0x9C0) != gid || *(short*)(e + 0x9B0) != 1) continue;
                *(short*)(e + 0x71C) = (short)nx; *(short*)(e + 0x71E) = (short)ny; *(int*)(e + 0x72C) = kachel;
                Umgesetzt++;
            }
        }

        private static void Takt(int takt)
        {
            try
            {
                byte* gb = _b + 0x64CCBB0;
                int anzahl = Math.Min(*(int*)(gb + 0x50), 20000);
                for (int z = 1 + (takt & 31); z < anzahl; z += 32)
                {
                    byte* g = gb + (long)z * 0x32C;
                    int typ = *(short*)(g + 0x12E), p = *(short*)(g + 0x132);
                    if (*(short*)(g + 0x12C) != 2 || (uint)typ >= 128 || !_typ[typ] || p < 1 || p > 8) continue;
                    int tx = *(short*)(g + 0x15A), ty = *(short*)(g + 0x15C);
                    if ((tx == 0 && ty == 0) || (uint)tx >= 800 || (uint)ty >= 800) continue;
                    if (_ruhe.TryGetValue(z, out int bis) && takt < bis && takt >= bis - 1000) continue;
                    int t = *(int*)(_b + 0x402FF2C + ty * 12) + tx;
                    bool gesperrt = (*(int*)(_b + 0x48F71B0 + (long)t * 4) & 0x50501481) != 0;
                    if (!gesperrt)
                    {
                        if (_umsetzen && _tasche.Value && Tasche(z, g, p, tx, ty, out int qx, out int qy))
                        {
                            *(short*)(g + 0x15A) = (short)qx; *(short*)(g + 0x15C) = (short)qy;
                            Verlegt++;
                            Drinnen(z, *(int*)(g + 0x134), qx, qy);
                            // Arbeiter, die an der alten Tür stehen (Gebäude +0x990), an die neue Tür setzen
                            byte* ein = _b + 0x67E8400;
                            int ne = Math.Min(*(int*)ein, 0x4000);
                            for (int i = 1; i < ne; i++)
                            {
                                byte* e = ein + (long)i * 0x490;
                                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x990) != z || *(short*)(e + 0x9B0) == 1) continue;
                                if (Math.Max(Math.Abs(*(short*)(e + 0x71C) - tx), Math.Abs(*(short*)(e + 0x71E) - ty)) > 1) continue;
                                if (MauerArbeiter.Versetze(i, p, qx, qy)) Versetzt++;
                            }
                            if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_doors_relocate] building {z} (type {typ}, player {p}): door {tx},{ty} in cut-off pocket → {qx},{qy}"); }
                        }
                        else _ruhe[z] = takt + 800;
                        continue;
                    }
                    Geprueft++;
                    _tuer(new IntPtr(gb), z, 1);
                    int nx = *(short*)(g + 0x15A), ny = *(short*)(g + 0x15C);
                    if (nx == tx && ny == ty) { _ruhe[z] = takt + 800; continue; }
                    _ruhe.Remove(z);
                    Verlegt++;
                    Drinnen(z, *(int*)(g + 0x134), nx, ny);
                    if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_doors_relocate] building {z} (type {typ}, player {p}): door {tx},{ty} → {nx},{ny}"); }
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_doors_relocate] " + ex); }
            }
        }
    }
}
