// o_siege_tent_engineers – Ingenieure kommen immer in ihr Zelt.
// Idee wie UCP3 „Improved Siegeengines“ (Monsterfish_), eigene Umsetzung nach der Beschreibung und der DE-Recherche
// daten\261208_RE_Belagerung.md (Punkt 2): Der Truppbefehl 0xF schickt einen Ingenieur nur los, wenn die Zelttür frei und
// erreichbar ist; der Ingenieur-Zustand 8 (0x14C430) tritt ein, wenn er höchstens 1 Kachel von der Tür steht, und gibt sonst
// auf – niemand schickt ihn erneut.
// Hier (C#, alle 50 Takte): je stehendem KI-Zelt (Typ 54, 80–84) fehlend = Bedarf 0xBCE20 − drin (+0x1F6) − unterwegs
// (Ingenieure mit +0x98E = Zelt, +0x6F8 = GlobalId, Befehl 8). Für jeden fehlenden ein untätiger Ingenieur desselben Spielers
// (Typ 30, Befehl 0 oder 0x69 = Sammelpunkt nach dem Rekrutieren, ohne Trupp +0x930) im Umkreis [Zelte] IngenieurRadius → Laufziel auf eine freie, erreichbare
// Nachbarkachel der Tür (+0x15A/+0x15C), Felder wie 0x120FF9: +0x98E = Zelt, +0x6F8 = GlobalId, +0x918 = 8.
using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Zeltingenieure
    {
        internal static int Geschickt;
        private static readonly System.Collections.Generic.Dictionary<int, string> _diag = new System.Collections.Generic.Dictionary<int, string>();
        internal static string DiagFuer(int zelt) { lock (_diag) return _diag.TryGetValue(zelt, out string d) ? d : "–"; }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BedarfFn(IntPtr gebaeude, int nr);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ZielFn(IntPtr einheiten, int einheit, int x, int y, int null5);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NavFn(IntPtr pf, int besitzer, int von, int nach, int null5);
        private static byte* _b;
        private static BedarfFn _bedarf;
        private static ZielFn _ziel;
        private static NavFn _nav;
        private static ConfigEntry<int> _radius;
        private static ConfigEntry<bool> _loggen;
        private static bool _fehler;
        private static string _grund = "";
        private static int _zeilen;
        private static readonly int[,] Nachbar = { { 0, 1 }, { 1, 0 }, { 0, -1 }, { -1, 0 }, { 1, 1 }, { -1, 1 }, { 1, -1 }, { -1, -1 } };

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _radius = cfg.Bind("SiegeTents", "EngineerRadius", 40, "Idle engineers are fetched for a tent from this far (tiles).");
            _loggen = cfg.Bind("SiegeTents", "EngineerLog", false, "Write engineers sent afterwards to the log (max 200 lines).");
            _bedarf = (BedarfFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xBCE20), typeof(BedarfFn));
            _ziel = (ZielFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x196280), typeof(ZielFn));
            _nav = (NavFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xE2610), typeof(NavFn));
            _freigabe = cfg.Bind("SiegeTents", "TroopReleaseSeconds", 60, "Let AI engineer troop groups without a tent wait this long (game seconds), then release them.");
            _austreten = (AustretenFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x123EA0), typeof(AustretenFn));
            SimTakt.Anmelden("zeltingenieure", Takt, "o_siege_tent_engineers");
        }

        private static bool IstZelt(int typ) => typ == 54 || (typ >= 80 && typ <= 84);

        // 09.12.: KI-Bautrupps (Verhalten +0x50 = 0x410, angelegt in 0x10CE90/0x119C00) ohne Zeltpunkt (+0x62C = 0) behalten ihre
        // Ingenieure, wenn die Geräteliste abbricht (0x10D322) oder der Zeltbau scheitert – nach [Zelte] TruppFreigabeSekunden
        // werden sie aus dem Trupp genommen (0x123EA0 wie KiAngriffDE Angriff.InRolle); danach holt sie der Teil oben ins nächste Zelt.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void AustretenFn(IntPtr gruppen, int einheit);
        private static AustretenFn _austreten;
        private static ConfigEntry<int> _freigabe;
        private static readonly System.Collections.Generic.Dictionary<int, int> _ohneZelt = new System.Collections.Generic.Dictionary<int, int>();
        internal static int Freigegeben;

        private static void TruppsFreigeben(int takt)
        {
            const long TRUPP = 0x7CC6720;
            byte* ein = _b + 0x67E8400;
            int n = Math.Min(*(int*)ein, 0x4000);
            var mitglieder = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<int>>();
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x6E6) != 30) continue;
                int t = *(short*)(e + 0x930);
                if (t <= 0) continue;
                byte* tr = _b + TRUPP + (long)t * 0x688;
                if (*(short*)(tr + 0x50) != 0x410 || *(short*)(tr + 0x62C) != 0) continue;
                int p = *(short*)(e + 0x6EE);
                if (p < 1 || p > 8 || *(int*)(_b + 0x8574C44 + p * 4) <= 0) continue;
                if (!mitglieder.TryGetValue(t, out var l)) mitglieder[t] = l = new System.Collections.Generic.List<int>();
                l.Add(i);
            }
            var weg = new System.Collections.Generic.List<int>();
            foreach (var k in _ohneZelt.Keys) if (!mitglieder.ContainsKey(k)) weg.Add(k);
            foreach (int k in weg) _ohneZelt.Remove(k);
            foreach (var kv in mitglieder)
            {
                if (!_ohneZelt.TryGetValue(kv.Key, out int seit)) { _ohneZelt[kv.Key] = takt; continue; }
                if (takt - seit < _freigabe.Value * 40) continue;
                foreach (int i in kv.Value)
                {
                    bool ok = false;
                    try { ok = SHCDESE.API.GameTribeManagerAPI.Instance.UnassignUnit(kv.Key, i); } catch { }
                    if (!ok) _austreten(new IntPtr(_b + TRUPP), i);
                    if (*(short*)(ein + (long)i * 0x490 + 0x930) == 0) Freigegeben++;
                }
                _ohneZelt.Remove(kv.Key);
                if (_loggen.Value && _zeilen++ < 200) Plugin.Log.LogInfo($"[o_siege_tent_engineers] troop group {kv.Key} without tent: {kv.Value.Count} engineers released");
            }
        }

        private static void Takt(int takt)
        {
            if (takt % 50 != 23) return;
            try
            {
                if (takt % 200 == 123) TruppsFreigeben(takt);
                byte* gb = _b + 0x64CCBB0;
                int anzahl = *(int*)(gb + 0x50);
                for (int z = 1; z < anzahl; z++)
                {
                    byte* g = gb + (long)z * 0x32C;
                    int typ = *(short*)(g + 0x12E), p = *(short*)(g + 0x132);
                    if (*(short*)(g + 0x12C) != 2 || !IstZelt(typ) || p < 1 || p > 8 || *(int*)(_b + 0x8574C44 + p * 4) <= 0) continue;
                    int gid = *(int*)(g + 0x134);
                    int bed = _bedarf(new IntPtr(gb), z), unt = Unterwegs(z, gid);
                    int fehlend = bed - *(short*)(g + 0x1F6) - unt;
                    _grund = "";
                    for (int k = 0; k < fehlend; k++)
                        if (!Schicken(z, g, gid, p)) break;
                    lock (_diag) _diag[z] = $"tent {z} P{p} need {bed} inside {*(short*)(g + 0x1F6)} on the way {unt} door {*(short*)(g + 0x15A)},{*(short*)(g + 0x15C)} {_grund}";
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_siege_tent_engineers] " + ex); }
            }
        }

        private static int Unterwegs(int zelt, int gid)
        {
            byte* ein = _b + 0x67E8400;
            int n = Math.Min(*(int*)ein, 0x4000), zahl = 0;
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (*(short*)(e + 0x6E6) == 30 && *(short*)(e + 0x6E4) == 2 && *(short*)(e + 0x918) == 8 &&
                    *(short*)(e + 0x98E) == zelt && *(int*)(e + 0x6F8) == gid) zahl++;
            }
            return zahl;
        }

        private static bool Schicken(int zelt, byte* g, int gid, int p)
        {
            int tx = *(short*)(g + 0x15A), ty = *(short*)(g + 0x15C), r = Math.Max(1, _radius.Value);
            byte* ein = _b + 0x67E8400;
            int n = Math.Min(*(int*)ein, 0x4000), best = 0, bestD = int.MaxValue, ing0 = 0;
            string abw = "";
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (*(short*)(e + 0x6E6) != 30 || *(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x6EE) != p) continue;
                ing0++;
                short bef = *(short*)(e + 0x918);
                if ((bef != 0 && bef != 0x69) || *(short*)(e + 0x930) != 0 || *(short*)(e + 0x8F8) != 0)
                {
                    if (abw.Length < 120) abw += $" {i}:B{*(short*)(e + 0x918)}T{*(short*)(e + 0x930)}D{*(short*)(e + 0x8F8)}";
                    continue;
                }
                int d = Math.Max(Math.Abs(*(short*)(e + 0x71C) - tx), Math.Abs(*(short*)(e + 0x71E) - ty));
                if (d <= r && d < bestD) { bestD = d; best = i; }
            }
            _grund = $"eng {ing0} free-best {best} d {bestD}{abw}";
            if (best == 0) return false;
            byte* ing = ein + (long)best * 0x490;
            int kachel = *(int*)(ing + 0x72C);
            int von = kachel > 0 ? *(short*)(_b + 0x50EC690 + (long)kachel * 2) : 0;
            string kg = "";
            for (int k = 0; k < 8; k++)
            {
                int x = tx + Nachbar[k, 0], y = ty + Nachbar[k, 1];
                if ((uint)x >= 800 || (uint)y >= 800 || _b[0x3A11EA4 + y * 800 + x] == 0) { kg += "v"; continue; }
                int t = *(int*)(_b + 0x402FF2C + y * 12) + x;
                if ((*(int*)(_b + 0x48F71B0 + (long)t * 4) & 0x4A7014B1) != 0) { kg += "f"; continue; }
                if (*(short*)(_b + 0x4B6AA50 + (long)t * 2) != 0 || *(short*)(_b + 0x4C559B0 + (long)t * 2) != 0) { kg += "b"; continue; }
                if (_nav(new IntPtr(_b + 0x60AD660), p, von, *(short*)(_b + 0x50EC690 + (long)t * 2), 0) == 0) { kg += "n"; continue; }
                if (_ziel(new IntPtr(ein), best, x, y, 0) == 0) { kg += "z"; continue; }
                *(short*)(ing + 0x98E) = (short)zelt;
                *(int*)(ing + 0x6F8) = gid;
                *(short*)(ing + 0x748) = 0;
                *(short*)(ing + 0x918) = 8;
                Geschickt++;
                if (_loggen.Value && _zeilen < 200) { _zeilen++; Plugin.Log.LogInfo($"[o_siege_tent_engineers] engineer {best} (player {p}) → tent {zelt} via {x},{y}"); }
                return true;
            }
            _grund += " neighbours " + kg;
            return false;
        }
    }
}
