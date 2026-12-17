// o_tunneler_stance – Tunnelgräber halten sich an die Trupp-Haltung.
// Idee wie UCP3 „Improved Tunnelers“ (Teil Tunnelgräber mit Haltungen); eigene Umsetzung nach daten\261208_RE_Tunnel2.md
// (Abschnitt 5): Die Haltung steht im Trupp (0x7CC6720 + Trupp·0x688, Wort +0x634: 0 Halten, 1 Defensiv, 2 Aggressiv), aber die
// Tunnelgräber-Funktion 0x12E400 ruft die Feindsuche der Soldaten (0x181890/0x18C160) nie auf – in den Leerlaufzuständen 5/6
// greifen Tunnelgräber nichts an. Nahkampf an sich können sie (Zustände 0x65/0x7A/0x6B).
// C# im Simulationstakt, alle [Tunnelgraeber] Takte: für jeden Trupp, der nur aus untätigen Tunnelgräbern (Zustand 5/6, nicht
// unter der Erde) besteht und Haltung Defensiv/Aggressiv hat, den nächsten Gegner im Umkreis (Defensiv RadiusDefensiv,
// Aggressiv RadiusAggressiv Felder, wie Vanilla-Soldaten 5/25) suchen und dem Trupp den Spielbefehl „Einheit angreifen“ geben
// (SE IssueTargettedCommand AttackUnit, Index + UID). Defensive Trupps laufen danach zu ihrem Platz zurück.
// Gilt für menschliche Spieler (KI-Tunnelgräber steuert die KI selbst), Einzelspieler.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using SHCDESE.API;
using SHCDESE.Interop.Enums;

namespace UcpDE
{
    internal static unsafe class Tunnelhaltung
    {
        internal static int Angriffe, Rueckwege;
        private const long EIN = 0x67E8400, TRUPP = 0x7CC6720, TEAM = 0x37EDF3C;
        private static byte* _b;
        private static ConfigEntry<int> _takt, _rDef, _rAgg;
        private static ConfigEntry<bool> _log;
        private static readonly Dictionary<int, int> _platz = new Dictionary<int, int>();   // Trupp-GlobalId → Platz (y<<16 | x) defensiver Trupps
        private static readonly Dictionary<int, int> _angriff = new Dictionary<int, int>(); // Trupp-GlobalId → Ziel-UID
        private static bool _fehler;
        private static int _zeilen, _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _takt = cfg.Bind("Tunnelers", "Ticks", 16, new ConfigDescription("o_tunneler_stance: this many simulation ticks between two enemy searches (vanilla soldiers 64/128).", new AcceptableValueRange<int>(4, 128)));
            _rDef = cfg.Bind("Tunnelers", "RadiusDefensive", 5, new ConfigDescription("o_tunneler_stance: search radius (tiles) for the Defensive stance.", new AcceptableValueRange<int>(1, 40)));
            _rAgg = cfg.Bind("Tunnelers", "RadiusAggressive", 25, new ConfigDescription("o_tunneler_stance: search radius (tiles) for the Aggressive stance.", new AcceptableValueRange<int>(1, 60)));
            _log = cfg.Bind("Tunnelers", "Log", false, "o_tunneler_stance: write attacks to the log (max 200 lines).");
            SimTakt.Anmelden("tunnelhaltung", Takt, "o_tunneler_stance");
        }

        private static short S(byte* p, int o) => *(short*)(p + o);
        private static bool IstKi(int p) => p >= 1 && p <= 8 && *(int*)(_b + 0x8574C44 + p * 4) > 0;
        private static int Team(int p) => *(int*)(_b + TEAM + p * 4);

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt) { _platz.Clear(); _angriff.Clear(); }
                _letzterTakt = takt;
                if (takt % _takt.Value != 0) return;
                byte* ein = _b + EIN;
                int n = Math.Min(*(int*)ein, 0x4000);
                // Trupps sammeln: nur Tunnelgräber? alle untätig?
                var trupps = new Dictionary<int, (bool nurTg, bool untaetig, int erster)>();
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (S(e, 0x6E4) != 2) continue;
                    int t = S(e, 0x930);
                    if (t <= 0) continue;
                    bool tg = S(e, 0x6E6) == 5;
                    short z = S(e, 0x918);
                    bool frei = tg && (z == 5 || z == 6) && *(sbyte*)(e + 0x987) <= 0 && S(e, 0x74E) == 0;
                    if (!trupps.TryGetValue(t, out var v)) v = (true, true, i);
                    trupps[t] = (v.nurTg && tg, v.untaetig && frei, v.erster);
                }
                foreach (var kv in trupps)
                {
                    int t = kv.Key;
                    if (!kv.Value.nurTg) continue;
                    byte* tr = _b + TRUPP + (long)t * 0x688;
                    int besitzer = *(int*)(tr + 0x2C);
                    if (besitzer < 1 || besitzer > 8 || IstKi(besitzer)) continue;
                    int gid = *(int*)(tr + 0x34);
                    short haltung = S(tr, 0x634);
                    byte* a = ein + (long)kv.Value.erster * 0x490;
                    int ax = S(a, 0x71C), ay = S(a, 0x71E);
                    if (haltung == 0) { _platz.Remove(gid); _angriff.Remove(gid); continue; }
                    if (!kv.Value.untaetig) continue;   // läuft, kämpft oder gräbt – nicht eingreifen
                    if (haltung == 1 && !_platz.ContainsKey(gid) && !_angriff.ContainsKey(gid)) _platz[gid] = (ay << 16) | (ushort)ax;
                    int r = haltung == 1 ? _rDef.Value : _rAgg.Value;
                    int cx = ax, cy = ay;
                    if (haltung == 1 && _platz.TryGetValue(gid, out int pl)) { cx = (short)(pl & 0xFFFF); cy = pl >> 16; }
                    int feind = Feind(besitzer, cx, cy, r, out int fuid);
                    if (feind > 0)
                    {
                        if (GameTribeManagerAPI.Instance.IssueTargettedCommand(t, TribeAICommand.AttackUnit, feind, fuid))
                        {
                            _angriff[gid] = fuid; Angriffe++;
                            if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo($"[o_tunneler_stance] troop group {t} (stance {haltung}) attacks unit {feind} ({S(ein + (long)feind * 0x490, 0x71C)},{S(ein + (long)feind * 0x490, 0x71E)})");
                        }
                        continue;
                    }
                    // kein Gegner mehr: defensive Trupps zurück auf ihren Platz
                    if (_angriff.Remove(gid) && haltung == 1 && _platz.TryGetValue(gid, out int zp))
                    {
                        int px = (short)(zp & 0xFFFF), py = zp >> 16;
                        if (Math.Max(Math.Abs(ax - px), Math.Abs(ay - py)) > 1)
                        {
                            GameTribeManagerAPI.Instance.IssueMoveHereCommand(t, px, py, false, 0, TribeMoveType.NoChange);
                            Rueckwege++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_tunneler_stance] " + ex); }
            }
        }

        // nächster lebender Gegner (Spieler eines anderen Teams) im Umkreis r (Felder, je Achse) um (cx, cy)
        private static int Feind(int p, int cx, int cy, int r, out int uid)
        {
            uid = 0;
            byte* ein = _b + EIN;
            int n = Math.Min(*(int*)ein, 0x4000), best = int.MaxValue, bi = 0, team = Team(p);
            for (int i = 1; i < n; i++)
            {
                byte* e = ein + (long)i * 0x490;
                if (S(e, 0x6E4) != 2) continue;
                int q = S(e, 0x6EE);
                if (q < 1 || q > 8 || q == p || Team(q) == team) continue;
                if (S(e, 0x6E6) == 5 && *(sbyte*)(e + 0x987) > 0) continue;   // Tunnelgräber unter der Erde
                int x = S(e, 0x71C), y = S(e, 0x71E);
                int dx = Math.Abs(x - cx), dy = Math.Abs(y - cy);
                if (dx > r || dy > r) continue;
                int d = dx * dx + dy * dy;
                if (d < best) { best = d; bi = i; uid = *(int*)(e + 0x6F0); }
            }
            return bi;
        }
    }
}
