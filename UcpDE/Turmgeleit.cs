// o_siege_tower_escort – Turmgeleit: Fernkämpfer begleiten einen fahrenden Belagerungsturm und gehen nach dem Andocken auf die Mauer.
// Idee wie UCP3 „Improved Siegeengines“ (Teil Fußtruppen fahren auf Türmen mit), Stufe 1 ohne sichtbares Mitfahren (DE hat dafür
// keinen Mechanismus); eigene Umsetzung nach daten\261209_RE_Oel_Turmtruppen.md (3.4):
// Turm = Einheit Typ 58. Fernkämpfer desselben Besitzers im Umkreis [Turmgeleit] Umkreis (3) um einen fahrenden Turm (+0x990 = 0)
// werden gebunden (höchstens 9 je Turm). Alle 40 Takte: Abstand > 2 → Laufziel Turmstandort (0x196280). Hat der Turm angedockt
// (+0x990 ≠ 0, Turm-Gebäude steht), bekommen alle Gebundenen die Mauerkachel des Turms (+0xA40/+0xA42) als Laufziel – sie gehen
// über das Turm-Gebäude auf die Mauer (Vanilla-Weg). Turm tot → Bindung gelöst. Standard: nur KI-Türme ([Turmgeleit] NurKI).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Turmgeleit
    {
        internal static int Gebunden, Nachgefuehrt, AufMauer;
        private const long EIN = 0x67E8400;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ZielFn(IntPtr einheiten, int u, int x, int y, int modus);
        private static ZielFn _ziel;
        private static byte* _b;
        private static ConfigEntry<int> _umkreis, _max;
        private static ConfigEntry<bool> _nurKi, _log;
        private static readonly HashSet<int> Fern = new HashSet<int> { 22, 23, 70, 72 };   // Bogen, Armbrust, arab. Bogen, Schleuderer
        private static readonly Dictionary<int, List<(int u, int uid)>> _bindung = new Dictionary<int, List<(int, int)>>(); // Turm-UID → Gebundene
        private static readonly Dictionary<int, int> _turmIdx = new Dictionary<int, int>();
        private static readonly HashSet<int> _vergeben = new HashSet<int>();   // UIDs, die schon einem Turm gehören
        private static readonly Dictionary<int, int> _dockTakt = new Dictionary<int, int>();
        internal static readonly HashSet<int> Oben = new HashSet<int>();       // Begleiter, die auf einer Mauerkachel standen
        internal static volatile int SpielerBefehl;                           // Turmknopf: Spieler, dessen Auswahl binden/lösen soll
        private static readonly HashSet<int> _spielerTurm = new HashSet<int>(); // Türme (UID), denen ein Mensch Begleiter gegeben hat
        private static bool _fehler;
        private static int _zeilen, _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            KiTaktik.Standard("SiegeTowerCrew", true, "o_siege_tower_escort: the AI siege guard (siege_reserve) escorts siege towers and goes up the wall with them.");
            _ziel = (ZielFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x196280), typeof(ZielFn));
            _umkreis = cfg.Bind("TowerEscort", "Radius", 3, new ConfigDescription("o_siege_tower_escort: ranged units within this radius (tiles) of a moving tower are bound to it.", new AcceptableValueRange<int>(1, 10)));
            _max = cfg.Bind("TowerEscort", "MaxEscorts", 9, new ConfigDescription("o_siege_tower_escort: max this many escorts per tower.", new AcceptableValueRange<int>(1, 20)));
            _nurKi = cfg.Bind("TowerEscort", "AiOnly", true, "o_siege_tower_escort: only AI towers (true) or also towers of human players.");
            _log = cfg.Bind("TowerEscort", "Log", false, "o_siege_tower_escort: write bindings and wall climbs to the log (max 200 lines).");
            KiTrupps.Starten(basis);
            SimTakt.Anmelden("turmgeleit", Takt, "o_siege_tower_escort");
        }

        private static short S(byte* p, int o) => *(short*)(p + o);
        private static bool IstKi(int p) => p >= 1 && p <= 8 && *(int*)(_b + 0x8574C44 + p * 4) > 0;
        private static void L(string s) { if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo("[o_siege_tower_escort] " + s); }

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt) { _bindung.Clear(); _turmIdx.Clear(); _vergeben.Clear(); _dockTakt.Clear(); Oben.Clear(); _spielerTurm.Clear(); SpielerBefehl = 0; }
                _letzterTakt = takt;
                KiTaktik.Takt(takt);
                if (SpielerBefehl != 0) { int sp = SpielerBefehl; SpielerBefehl = 0; AuswahlBinden(sp); }
                if (takt % 40 != 7) return;
                byte* ein = _b + EIN;
                int n = Math.Min(*(int*)ein, 0x4000);
                // Türme sammeln
                var tuerme = new List<int>();
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (S(e, 0x6E4) != 2 || S(e, 0x6E6) != 58) continue;
                    int p = S(e, 0x6EE);
                    if (p < 1 || p > 8 || (_nurKi.Value && !IstKi(p) && !_spielerTurm.Contains(*(int*)(e + 0x6F0)))) continue;
                    tuerme.Add(i);
                    _turmIdx[*(int*)(e + 0x6F0)] = i;
                }
                // tote Türme lösen
                var weg = new List<int>();
                foreach (var kv in _bindung)
                {
                    if (_turmIdx.TryGetValue(kv.Key, out int ti) && *(int*)(ein + (long)ti * 0x490 + 0x6F0) == kv.Key && S(ein + (long)ti * 0x490, 0x6E4) == 2) continue;
                    weg.Add(kv.Key);
                }
                foreach (int k in weg) { KiLoesen(k); foreach (var g in _bindung[k]) _vergeben.Remove(g.uid); _bindung.Remove(k); _turmIdx.Remove(k); }

                foreach (int ti in tuerme)
                {
                    byte* t = ein + (long)ti * 0x490;
                    int tuid = *(int*)(t + 0x6F0), p = S(t, 0x6EE), tx = S(t, 0x71C), ty = S(t, 0x71E);
                    if (!_bindung.TryGetValue(tuid, out var liste)) _bindung[tuid] = liste = new List<(int, int)>();
                    liste.RemoveAll(g => !Lebt(g.u, g.uid));
                    bool angedockt = S(t, 0x990) != 0;
                    if (angedockt)
                    {
                        // bis zu 15 s nach dem Andocken immer wieder zur Mauer schicken (die KI verplant freie Schützen sonst neu)
                        if (!_dockTakt.TryGetValue(tuid, out int seit)) { _dockTakt[tuid] = seit = takt; }
                        int mx = S(t, 0xA40), my = S(t, 0xA42);
                        bool fertig = takt - seit > 600;
                        foreach (var g in liste)
                        {
                            byte* e = ein + (long)g.u * 0x490;
                            int k = *(int*)(_b + 0x402FF2C + S(e, 0x71E) * 12) + S(e, 0x71C);
                            int fk = *(int*)(_b + 0x48F71B0 + (long)k * 4), gk = *(short*)(_b + 0x4B6AA50 + (long)k * 2);
                            if ((fk & 0x100) != 0 || (fk & 0x10000000) != 0 && gk > 0 && gk != S(t, 0x990)) { Oben.Add(g.uid); continue; }
                            var (zx, zy) = Mauerplatz(p, g.u, mx, my, S(t, 0x990));
                            int erg = _ziel(new IntPtr(ein), g.u, zx, zy, 0); AufMauer++;
                            int km = *(int*)(_b + 0x402FF2C + my * 12) + mx;
                            L($"  unit {g.u} @{S(e, 0x71C)},{S(e, 0x71E)} Z{S(e, 0x918)} area {*(short*)(_b + 0x50EC690 + (long)k * 2)} → spot {zx},{zy} wall area {*(short*)(_b + 0x50EC690 + (long)km * 2)} flags 0x{*(int*)(_b + 0x48F71B0 + (long)km * 4):X} bld {*(short*)(_b + 0x4B6AA50 + (long)km * 2)}; order {erg}, +0x990 {S(t, 0x990)}, tower Z{S(t, 0x918)} job {S(t, 0x9F4):X}");
                        }
                        if (takt == seit) L($"tower {ti} (player {p}) docked – {liste.Count} escorts to the wall {mx},{my}");
                        if (fertig) { KiLoesen(tuid); foreach (var g in liste) _vergeben.Remove(g.uid); liste.Clear(); }
                        continue;
                    }
                    // neue Begleiter binden
                    int r = _umkreis.Value;
                    bool crew = IstKi(p) && KiTaktik.Schalter(p, "SiegeTowerCrew") && *(short*)(t + 0x9F4) == 0x17;   // nur Türme mit Mauerauftrag
                    bool selbst = !_nurKi.Value || IstKi(p);   // Türme eines Menschen binden sonst nur auf Befehl
                    for (int i = 1; selbst && i < n && liste.Count < _max.Value; i++)
                    {
                        byte* e = ein + (long)i * 0x490;
                        if (S(e, 0x6E4) != 2 || S(e, 0x6EE) != p) continue;
                        bool wache = crew && S(e, 0xA82) == 19 && KiTrupps.Kaempfer(S(e, 0x6E6)) && S(e, 0x6E6) != 28 && S(e, 0x6E6) != 74;   // Reiter klettern nicht
                        if (!wache && !Fern.Contains(S(e, 0x6E6))) continue;
                        int uid = *(int*)(e + 0x6F0);
                        if (_vergeben.Contains(uid)) continue;
                        int rr = wache ? Math.Max(r, 30) : r;
                        if (Math.Abs(S(e, 0x71C) - tx) > rr || Math.Abs(S(e, 0x71E) - ty) > rr) continue;
                        liste.Add((i, uid)); _vergeben.Add(uid); Gebunden++;
                        L($"tower {ti} (player {p}) binds unit {i} (type {S(e, 0x6E6)})");
                    }
                    // KI: Begleiter in einen eigenen Trupp nehmen, sonst gibt ihnen das Spiel im nächsten KI-Takt andere Befehle (U58: bis 163 Felder weg)
                    if (IstKi(p) && liste.Count > 0)
                    {
                        var leute = new List<int>();
                        foreach (var g in liste) leute.Add(g.u);
                        string zweck = "Turm" + tuid;
                        var abt = KiTrupps.Von(p, zweck);
                        if (abt.Count == 0) KiTrupps.Abzweigen(p, leute, zweck, 0); else KiTrupps.Aufnehmen(abt[0], leute);
                    }
                    // nachführen
                    foreach (var g in liste)
                    {
                        byte* e = ein + (long)g.u * 0x490;
                        if (Math.Max(Math.Abs(S(e, 0x71C) - tx), Math.Abs(S(e, 0x71E) - ty)) <= 2) continue;
                        _ziel(new IntPtr(ein), g.u, tx, ty, 0);
                        Nachgefuehrt++;
                    }
                }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_siege_tower_escort] " + ex); } }
        }

        // Wohin hinter der Rampe? Die Andockkachel selbst ist oft eine nicht begehbare Zinne (Wegegebiet 0); dann die nächste Mauer-/Turmkachel
        // im Umkreis von 6 Feldern, die der Begleiter wirklich erreichen kann.
        private static (int X, int Y) Mauerplatz(int p, int u, int mx, int my, int turmGebaeude)
        {
            byte* e = _b + EIN + (long)u * 0x490;
            int ex = S(e, 0x71C), ey = S(e, 0x71E), best = int.MaxValue; (int, int) ziel = (mx, my);
            for (int dy = -6; dy <= 6; dy++)
                for (int dx = -6; dx <= 6; dx++)
                {
                    int k = KiBurgring.Kachel(mx + dx, my + dy);
                    if (k == 0 || *(short*)(_b + 0x50EC690 + (long)k * 2) == 0) continue;
                    int fl = *(int*)(_b + 0x48F71B0 + (long)k * 4), geb = *(short*)(_b + 0x4B6AA50 + (long)k * 2);
                    bool mauer = (fl & 0x100) != 0;
                    if (!mauer && ((fl & 0x10000000) == 0 || geb <= 0 || geb == turmGebaeude)) continue;   // auch Wehrtürme, nicht der Belagerungsturm selbst
                    int d = (mauer ? 0 : 100) + dx * dx + dy * dy + (*(short*)(_b + 0x4C559B0 + (long)k * 2) != 0 ? 4 : 0);   // freie Kacheln zuerst
                    if (d >= best || !KiBurgring.Erreichbar(p, ex, ey, mx + dx, my + dy)) continue;
                    best = d; ziel = (mx + dx, my + dy);
                }
            return ziel;
        }

        private static void KiLoesen(int tuid)
        {
            for (int p = 1; p <= 8; p++) KiTrupps.EntlasseAlle(p, "Turm" + tuid);
        }

        internal static bool Fusstruppe(int typ) => KiTrupps.Kaempfer(typ) && typ != 28 && typ != 74;

        // hat der Spieler einen Turm, der noch nicht angedockt ist?
        internal static bool HatTurm(int p) => NaechsterTurm(p, -1, -1) > 0;

        private static int NaechsterTurm(int p, int x, int y)
        {
            if (_b == null || p < 1 || p > 8) return 0;
            byte* ein = _b + EIN;
            int n = Math.Min(*(int*)ein, 0x4000), best = int.MaxValue, bi = 0;
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (S(e, 0x6E4) != 2 || S(e, 0x6E6) != 58 || S(e, 0x6EE) != p || S(e, 0x990) != 0) continue;
                if (x < 0) return i;
                int d = Math.Max(Math.Abs(S(e, 0x71C) - x), Math.Abs(S(e, 0x71E) - y));
                if (d < best) { best = d; bi = i; }
            }
            return bi;
        }

        // Auswahl des Spielers (+0x68C) an seinen nächsten Turm binden; ist einer davon schon gebunden, stattdessen lösen
        private static void AuswahlBinden(int p)
        {
            byte* ein = _b + EIN;
            int n = Math.Min(*(int*)ein, 0x4000);
            var wahl = new List<(int u, int uid)>();
            bool schon = false;
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (S(e, 0x6E4) != 2 || S(e, 0x6EE) != p || S(e, 0x68C) == 0 || !Fusstruppe(S(e, 0x6E6))) continue;
                int uid = *(int*)(e + 0x6F0);
                wahl.Add((i, uid));
                schon |= _vergeben.Contains(uid);
            }
            if (wahl.Count == 0) return;
            if (schon)
            {
                foreach (var g in wahl) if (_vergeben.Remove(g.uid)) foreach (var l in _bindung.Values) l.RemoveAll(x => x.uid == g.uid);
                L($"player {p}: escorts released");
                return;
            }
            byte* a = ein + (long)wahl[0].u * 0x490;
            int t = NaechsterTurm(p, S(a, 0x71C), S(a, 0x71E));
            if (t <= 0) return;
            int tuid = *(int*)(ein + (long)t * 0x490 + 0x6F0);
            _spielerTurm.Add(tuid);
            _turmIdx[tuid] = t;
            if (!_bindung.TryGetValue(tuid, out var liste)) _bindung[tuid] = liste = new List<(int, int)>();
            foreach (var g in wahl)
            {
                if (liste.Count >= _max.Value) break;
                liste.Add(g); _vergeben.Add(g.uid); Gebunden++;
            }
            L($"player {p}: {liste.Count} escorts at tower {t}");
        }

        private static bool Lebt(int u, int uid)
        {
            byte* e = _b + EIN + (long)u * 0x490;
            return *(int*)(e + 0x6F0) == uid && S(e, 0x6E4) == 2;
        }
    }
}
