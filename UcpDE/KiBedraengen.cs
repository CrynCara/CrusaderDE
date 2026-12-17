// ai_siege_harass_together – Katapulte und Feuerballisten, mit denen die KI eine Burg bedrängt (Rolle 21), greifen gemeinsam von einer Seite an.
// Eigener Nachbau der aic-tactics-Felder CoordinatedSiegeHarassment und SiegeHarassMinEngines (nur Anleitung gelesen), Grundlage
// daten\261210_Abgleich_aic_tactics.md (B3). Vanilla: jedes Gerät sucht und fährt allein, sie tröpfeln einzeln ein.
// Seite = Himmelsrichtung vom Ziel-Bergfried zum eigenen. Feuerplatz in ¾ der kürzeren Reichweite VOR DER ÄUSSERSTEN MAUER (nur Katapulte 54, mit
// Feuerballiste 39 Kacheln), Warteplatz 20 dahinter. Bis 0.21.1 zählte der Abstand ab dem Bergfried: Geräte fuhren bis unter die Mauern und starben
// wartend im Beschuss (Vergleich 11.12.2026: 0–107 Schuss statt 103–433; Vanilla schießt aus 80–95 Kacheln vom Bergfried auf die Außenmauer).
// Besetzte Geräte fahren zum Warteplatz (0x196280 + Zustand 1) und halten dort (+0xA14 negativ:
// das Spiel zählt nur hoch und sucht kein Ziel). Warten SiegeHarassMinEngines dort, fahren alle vor und schießen nach Spielregel.
// Nach 800 Takten Warten dürfen zwei (oder ein einziges) vor. Schießt schon eines, fährt ein neues gleich auf einen Feuerplatz.
// Kein Schuss in 800 Takten oder Seite nicht erreichbar → nächste Seite. Geräte, die zielen oder schießen (Zustand 2, 4, 8), bleiben unberührt.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class KiBedraengen
    {
        internal static int ZumWarteplatz, Aufbruch, Vor, Seitenwechsel;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ZielFn(IntPtr einheiten, int einheit, int x, int y, int null5);
        private static ZielFn _ziel;
        private sealed class Geraet { public int Phase, Seit, X, Y; }   // 0 neu, 1 zum Warteplatz, 2 wartet, 3 fährt vor, 4 frei
        private sealed class Lage { public int Ziel, Seite = -1, LetzterSchuss, WartetSeit = -1; }
        private static readonly Dictionary<int, Geraet> _geraete = new Dictionary<int, Geraet>();   // UID
        private static readonly Dictionary<int, Lage> _lage = new Dictionary<int, Lage>();          // Spieler
        private static int _letzter = int.MaxValue;
        private static bool _fehler;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            KiBurgring.Starten(basis);
            _ziel = (ZielFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x196280), typeof(ZielFn));
            KiTaktik.Standard("CoordinatedSiegeHarassment", true, "ai_siege_harass_together: AI catapults/fire ballistas gather and attack together from one side.");
            KiTaktik.Standard("SiegeHarassMinEngines", 3, "ai_siege_harass_together: this many siege engines must stand at the waiting spot (0/1 = each alone).", 0, 20);
            SimTakt.Anmelden("kibedraengen", Takt, "ai_siege_harass_together");
        }

        // SiegeTargeting (ai_catapult_targets) soll geführte Geräte nicht vorzeitig anhalten
        internal static bool Gefuehrt(int i) => _geraete.TryGetValue(*(int*)(KiBurgring.Einheit(i) + 0x6F0), out var g) && g.Phase >= 1 && g.Phase <= 2;

        private static int X(int i) => *(short*)(KiBurgring.Einheit(i) + 0x71C);
        private static int Y(int i) => *(short*)(KiBurgring.Einheit(i) + 0x71E);

        private static void Takt(int takt)
        {
            if (takt < _letzter) { _geraete.Clear(); _lage.Clear(); }
            _letzter = takt;
            KiTaktik.Takt(takt);
            if (takt % 20 != 9) return;
            try
            {
                var je = new List<int>[9];
                for (int i = 1, n = KiBurgring.EinheitenZahl; i < n; i++)
                {
                    byte* e = KiBurgring.Einheit(i);
                    int typ = *(short*)(e + 0x6E6), p = *(short*)(e + 0x6EE);
                    if ((typ != 39 && typ != 77) || *(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x8F8) != 0 || *(short*)(e + 0xA82) != 21 || *(short*)(e + 0xA0C) != 2 || !KiBurgring.IstKi(p)) continue;
                    (je[p] ?? (je[p] = new List<int>())).Add(i);
                }
                for (int p = 1; p <= 8; p++) if (je[p] != null && KiTaktik.Schalter(p, "CoordinatedSiegeHarassment")) Spieler(p, je[p], takt);
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_siege_harass_together] " + ex); } }
        }

        private static void Spieler(int p, List<int> l, int takt)
        {
            int q = *(int*)(KiBurgring.Spieler(p) + 0x2BD8);
            if (!KiBurgring.IstFeind(p, q) || !KiBurgring.Bergfried(q, out int kx, out int ky) || !KiBurgring.Bergfried(p, out int px, out int py)) return;
            if (!_lage.TryGetValue(p, out var la) || la.Ziel != q)
                _lage[p] = la = new Lage { Ziel = q, Seite = ((int)Math.Round(Math.Atan2(py - ky, px - kx) * 8 / Math.PI) % 16 + 16) % 16, LetzterSchuss = takt };
            bool ballist = l.Exists(i => *(short*)(KiBurgring.Einheit(i) + 0x6E6) == 77);
            int weit = ballist ? 39 : 54;

            bool schiesst = false; int wartend = 0;
            foreach (int i in l)
            {
                byte* e = KiBurgring.Einheit(i);
                int uid = *(int*)(e + 0x6F0), z = *(short*)(e + 0x918);
                if (!_geraete.TryGetValue(uid, out var g)) _geraete[uid] = g = new Geraet { Seit = takt };
                if (z == 2 || z == 4 || z == 8) { schiesst = true; la.LetzterSchuss = takt; if (g.Phase < 4) { g.Phase = 4; g.Seit = takt; } }
                if ((g.Phase == 1 || g.Phase == 3) && takt - g.Seit > 4000) { g.Phase = 4; g.Seit = takt; }   // kommt nicht an: Spielregel
                if (g.Phase == 1 && (Math.Max(Math.Abs(X(i) - g.X), Math.Abs(Y(i) - g.Y)) <= 5 || (z == 0 && takt - g.Seit > 60))) { g.Phase = 2; g.Seit = takt; }
                if (g.Phase == 3 && (Math.Max(Math.Abs(X(i) - g.X), Math.Abs(Y(i) - g.Y)) <= 3 || (z == 0 && takt - g.Seit > 60))) { g.Phase = 4; g.Seit = takt; }
                if (g.Phase == 2) wartend++;
            }
            // Die 800 Takte ohne Schuss zählen erst ab der Ankunft am Feuerplatz; sonst war die Frist bei langer Anfahrt schon abgelaufen
            // und das Gerät wurde sofort auf die nächste Seite geschickt, ohne je zu schießen.
            if (!schiesst && takt - la.LetzterSchuss > 800 && l.Exists(i => G(i).Phase == 4) && l.TrueForAll(i => G(i).Phase != 4 || takt - G(i).Seit > 800))
            {
                la.Seite = (la.Seite + 1) % 16; la.LetzterSchuss = takt; Seitenwechsel++;
                foreach (int i in l) if (G(i).Phase == 4) { G(i).Phase = 0; G(i).Seit = takt; }
            }
            int min = KiTaktik.Zahl(p, "SiegeHarassMinEngines"), ch = *(int*)(KiBurgring.Spieler(p) + 0x2300);
            int hoechst = ch > 0 ? *(int*)(KiBurgring.B + 0x404C950 + (long)(ch - 1) * 0x5E4 + 0x1F0) : 0;   // max_harrasment_machines
            if (hoechst > 0 && min > hoechst) min = hoechst;   // auf mehr Geräte zu warten, als die KI je baut, ist sinnlos
            if (wartend == 0) la.WartetSeit = -1; else if (la.WartetSeit < 0) la.WartetSeit = takt;
            bool los = wartend > 0 && (wartend >= min || schiesst || (takt - la.WartetSeit >= 800 && (wartend >= 2 || !l.Exists(i => G(i).Phase < 2))) || takt - la.WartetSeit >= 1600);   // ein einzelnes wartete sonst ewig, wenn das andere nie kam
            if (los && wartend > 1) Aufbruch++;

            int nr = 0;
            foreach (int i in l)
            {
                var g = G(i);
                byte* e = KiBurgring.Einheit(i);
                int k = nr++;
                if (g.Phase == 0)
                {
                    if (*(short*)(e + 0x918) != 0 && *(short*)(e + 0x918) != 9) continue;   // nur stehende Geräte anfassen
                    bool gleichVor = schiesst || min <= 1;
                    if (!Platz(p, i, kx, ky, la, gleichVor ? weit : weit + 20, k, out int x, out int y)) { g.Phase = 4; continue; }
                    Fahren(i, x, y); g.X = x; g.Y = y; g.Seit = takt;
                    g.Phase = gleichVor ? 3 : 1;
                    if (gleichVor) Vor++; else ZumWarteplatz++;
                }
                else if (g.Phase == 2)
                {
                    if (!los) { *(int*)(e + 0xA14) = -50; continue; }
                    *(int*)(e + 0xA14) = 0;
                    if (Platz(p, i, kx, ky, la, weit, k, out int x, out int y)) { Fahren(i, x, y); g.X = x; g.Y = y; g.Phase = 3; Vor++; } else g.Phase = 4;
                    g.Seit = takt;
                }
            }
            if (los) la.WartetSeit = -1;
        }

        private static Geraet G(int i) => _geraete[*(int*)(KiBurgring.Einheit(i) + 0x6F0)];

        private static void Fahren(int i, int x, int y)
        {
            byte* e = KiBurgring.Einheit(i);
            *(int*)(e + 0xA14) = 0;
            _ziel(new IntPtr(KiBurgring.B + KiBurgring.EIN), i, x, y, 0);
            *(short*)(e + 0x918) = 1;
        }

        // Entfernung vom Bergfried in Richtung w, ab der jede Befestigung der Zielburg mindestens „weit“ Kacheln weg ist
        private static int Radius(int q, int kx, int ky, double w, int weit)
        {
            var burg = KiBurgring.Lesen(q, _letzter);
            if (burg == null) return weit;
            for (int r = weit; r < weit + 80; r++)
            {
                int x = kx + (int)Math.Round(Math.Cos(w) * r), y = ky + (int)Math.Round(Math.Sin(w) * r);
                bool gut = true;
                foreach (int d in burg.Def) if (Math.Max(Math.Abs(x - (d >> 16)), Math.Abs(y - (d & 0xFFFF))) < weit) { gut = false; break; }
                if (gut) return r;
            }
            return weit + 80;
        }

        // Platz im Abstand „weit“ von den Mauern auf der Angriffsseite (seitlich versetzt); ist sie nicht erreichbar, die nächste Seite
        private static bool Platz(int p, int i, int kx, int ky, Lage la, int weit, int nr, out int x, out int y)
        {
            x = y = 0;
            for (int s = 0; s < 16; s++)
            {
                double w = (la.Seite + s) * Math.PI / 8;
                int r = Radius(la.Ziel, kx, ky, w, weit);
                for (int versuch = 0; versuch < 9; versuch++)
                {
                    int v = (nr + versuch) % 9, quer = ((v + 1) / 2) * (v % 2 == 0 ? 1 : -1) * 5;
                    x = kx + (int)Math.Round(Math.Cos(w) * r - Math.Sin(w) * quer);
                    y = ky + (int)Math.Round(Math.Sin(w) * r + Math.Cos(w) * quer);
                    if (!KiBurgring.Frei(KiBurgring.Kachel(x, y)) || !KiBurgring.Erreichbar(p, X(i), Y(i), x, y)) continue;
                    if (s > 0) { la.Seite = (la.Seite + s) % 16; Seitenwechsel++; }
                    return true;
                }
            }
            return false;
        }
    }
}
