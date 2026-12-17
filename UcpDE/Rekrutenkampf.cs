// o_recruit_run / o_recruit_ranged_fight – restliche Teile von „Smarter Recruits“ (Monsterfish_).
// Eigene Umsetzung nur nach der Beschreibung; Belege in BERICHT.md (Agent rekruten, 10.12.2026) und daten\261208_RE_Rekruten_AttackMove.md.
//
// o_recruit_run: Rekruten mit Haltung „Angriff“ rennen zum Sammelpunkt. Im Sammelpunkt-Zustand 0x69 rührt das Spiel den Lauf-Merker
// +0x916 bei Bogenschütze, Speerträger, Streitkolben, Ritter und Mönch nicht an (0 = gehen); Arab. Bogen, Schleuderer und Sklave
// rennen dort schon in Vanilla. Hier: +0x916 = 1 (Ritter 2, wie beim Spielerbefehl 0x1496B5), solange die Einheit unterwegs ist.
// Die Renn-Bilder (+0x660 = 0x81, Ritter +0x688 = 8) setzt der Hook 0x18411A gleich nach der Typfunktion, die +0x660 in 0x69 jeden
// Takt auf 1 (gehen) stellt.
//
// o_recruit_ranged_fight: Fernkämpfer auf dem Weg zum Sammelpunkt. Vanilla sucht in 0x69 erst nach der Ankunft Gegner; und wer am
// Sammelpunkt geschossen hat, bleibt danach für immer untätig (0x69 ist weg), folgt also einem verschobenen Sammelpunkt nicht mehr.
// Unterwegs (Haltung ≠ Halten) alle 16 Takte Zielsuche 0x18E9A0; Treffer → anhalten (0x197950) und Zustand 0x65 wie beim Auftrag 0x21
// (0x11F24E…0x11F2E8): angekommen → 0 → Vanilla schießt. Danach untätig und kein Ziel mehr → Rekrutenmerker +0x708 = 1 und Zustand 0:
// das Spiel liest den Sammelpunkt neu und schickt die Einheit hin. Gilt bis der Spieler die Einheit auswählt oder ihr befiehlt.
// Nur Einheiten von Menschen. Vorerst für den Einzelspieler gedacht, wie o_recruit_stance.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UcpDE
{
    internal static unsafe class Rekrutenkampf
    {
        internal static int Gerannt, Angehalten, Zurueck, Entlassen, EntlassenWahl;

        private const int EIN = 0x67E8400, TRUPP = 0x7CC6720;
        private static readonly HashSet<int> Renner = new HashSet<int> { 22, 24, 26, 28, 37 };
        // Typ → Sichtgrenze +0x8FE, ab der die Typfunktion in 0x69 bzw. 0 überhaupt sucht (Feinpunkte, 8 = 1 Kachel)
        private static readonly Dictionary<int, int> Fern = new Dictionary<int, int> { { 22, 0x190 }, { 23, 0x190 }, { 70, 0x190 }, { 72, 0x190 }, { 82, 0x190 }, { 76, 0xA0 }, { 81, 0xA0 } };

        private sealed class Lauf { public int Ziel, Ruhe, Sperre; public bool Geschossen; }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SucheFn(IntPtr einheiten, int einheit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void HaltFn(IntPtr einheiten, int einheit);
        private static SucheFn _suche;
        private static HaltFn _halt;
        private static byte* _b;
        private static readonly HashSet<int> _rennt = new HashSet<int>();                     // UID
        private static readonly Dictionary<int, Lauf> _lauf = new Dictionary<int, Lauf>();    // UID
        private static int _letzterRenn = int.MaxValue, _letzterFern = int.MaxValue;
        private static bool _fehlerRenn, _fehlerFern;

        internal static void RennenStarten(IntPtr basis)
        {
            _b = (byte*)basis;
            SimTakt.Anmelden("rekrutenrennen", TaktRennen, "o_recruit_run");
        }

        internal static void FernStarten(IntPtr basis)
        {
            _b = (byte*)basis;
            _suche = (SucheFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x18E9A0), typeof(SucheFn));
            _halt = (HaltFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0x197950), typeof(HaltFn));
            SimTakt.Anmelden("rekrutenfern", TaktFern, "o_recruit_ranged_fight");
        }

        private static short S(byte* p, int o) => *(short*)(p + o);
        private static bool IstMensch(int p) => p >= 1 && p <= 8 && *(int*)(_b + 0x8574C44 + p * 4) <= 0;
        // wie 0x188340
        private static bool Steht(byte* e) => S(e, 0x74E) == 0 && (S(e, 0x8EC) == 0 || (S(e, 0x71C) == S(e, 0x744) && S(e, 0x71E) == S(e, 0x746)));
        private static int Haltung(byte* e)
        {
            int t = S(e, 0x930);
            return t <= 0 ? 0 : *(short*)(_b + TRUPP + (long)t * 0x688 + 0x634);
        }

        // ---------------------------------------------------------------- o_recruit_run
        private static void TaktRennen(int takt)
        {
            try
            {
                if (takt < _letzterRenn) _rennt.Clear();
                _letzterRenn = takt;
                byte* ein = _b + EIN;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    int typ = S(e, 0x6E6);
                    if (!Renner.Contains(typ)) continue;
                    int uid = *(int*)(e + 0x6F0);
                    bool da = S(e, 0x6E4) == 2 && S(e, 0x8F8) == 0;
                    short z = S(e, 0x918);
                    // +0x914 ist Vanillas Grund zu gehen (steile Stufe, 0x19B368). +0xA64 (Gleichschritt im Trupp, 0x19B49D: Trupp +0x56C == 0)
                    // zählt hier nicht: es steht bei jedem Mitglied eines nicht rennenden Trupps auf 1, also bei jedem Rekruten.
                    bool soll = da && z == 0x69 && IstMensch(S(e, 0x6EE)) && !Steht(e) && S(e, 0x914) == 0 && Haltung(e) == 2;
                    if (soll)
                    {
                        if (S(e, 0x916) == 0) { *(short*)(e + 0x916) = (short)(typ == 28 ? 2 : 1); if (_rennt.Add(uid)) Gerannt++; }
                    }
                    else if (_rennt.Contains(uid))
                    {
                        // Im Gefecht 0x6A bleibt der Merker wie bei Vanilla stehen; alle anderen Zustände setzen ihn selbst.
                        if (da && z == 0x6A) continue;
                        _rennt.Remove(uid);
                        if (da && z == 0x69 && S(e, 0x916) > 0) *(short*)(e + 0x916) = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_fehlerRenn) { _fehlerRenn = true; Plugin.Log.LogError("[o_recruit_run] " + ex); }
            }
        }

        // ---------------------------------------------------------------- o_recruit_ranged_fight
        private static void TaktFern(int takt)
        {
            try
            {
                if (takt < _letzterFern) _lauf.Clear();
                _letzterFern = takt;
                byte* ein = _b + EIN;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (!Fern.TryGetValue(S(e, 0x6E6), out int sicht)) continue;
                    int uid = *(int*)(e + 0x6F0);
                    _lauf.TryGetValue(uid, out Lauf l);
                    if (S(e, 0x6E4) != 2 || S(e, 0x8F8) != 0) { if (l != null) _lauf.Remove(uid); continue; }
                    short z = S(e, 0x918);
                    if (l == null && (z != 0x69 || S(e, 0x68C) != 0 || !IstMensch(S(e, 0x6EE)))) continue;
                    int ziel = (S(e, 0x746) << 16) | (ushort)S(e, 0x744);
                    if (l == null) _lauf[uid] = l = new Lauf { Ziel = ziel };
                    // Der Spieler übernimmt: ausgewählt, oder Marsch zu einem anderen Ziel. +0x9F4 taugt nicht als Zeichen: Vanilla gibt
                    // Fernkämpfern in 0x65 mit Haltung ≠ Halten selbst den Auftrag 0x21 (0x13FDC5, gilt im Einzelspieler auch für Menschen,
                    // 0x8574BCC ist für alle −1) → +0x9F4 = 4, danach 3 (0x18ECC2). Bei 4 verfolgt die Einheit ein Ziel.
                    bool jagt = S(e, 0x9F4) == 4;
                    bool gewaehlt = S(e, 0x68C) != 0;
                    if (gewaehlt || (z == 0x65 && !jagt && S(e, 0x8EC) != 0 && !Steht(e) && !Nahe(ziel, l.Ziel))) { if (Entlassen < 8) Plugin.Log.LogInfo($"[o_recruit_ranged_fight] released {i}: state {z:X} target {(short)ziel},{ziel >> 16} rally {(short)l.Ziel},{l.Ziel >> 16} place {S(e, 0x71C)},{S(e, 0x71E)} 9F4 {S(e, 0x9F4)} 8EC {S(e, 0x8EC)} chosen {gewaehlt}");
                        _lauf.Remove(uid); Entlassen++; if (gewaehlt) EntlassenWahl++; continue; }
                    if (z == 0x65)
                    {
                        // Vanillas Rückweg nach dem Auftrag (0x18ECFA, 0x65 zum gemerkten Laufziel) → wieder Rekrutenmarsch
                        if (!jagt && S(e, 0x8EC) != 0 && !Steht(e)) *(short*)(e + 0x918) = 0x69;
                        l.Ruhe = 0;
                        continue;
                    }
                    if (z >= 4 && z <= 6) { l.Geschossen = true; l.Ruhe = 0; continue; }
                    if (z == 0x69)
                    {
                        l.Ziel = ziel; l.Ruhe = 0;
                        if (Steht(e)) { l.Geschossen = false; l.Sperre = 0; continue; }                  // am Sammelpunkt sucht Vanilla selbst
                        if (((takt + i) & 15) != 0 || takt < l.Sperre || jagt || Haltung(e) == 0) continue;
                        if (!Ziel(e, i, sicht)) continue;
                        _halt(new IntPtr(ein), i);
                        *(short*)(e + 0x918) = 0x65;
                        *(int*)(e + 0x908) = 0;
                        l.Geschossen = false;
                        Angehalten++;
                        continue;
                    }
                    if (!Ruht(S(e, 0x6E6), z)) { l.Ruhe = 0; continue; }
                    if (++l.Ruhe < 12 || (l.Ruhe & 7) != 0) continue;
                    if (Ziel(e, i, sicht)) continue;                                                     // Vanilla schießt gleich weiter
                    if (!l.Geschossen) l.Sperre = takt + 120;                                            // umsonst angehalten: erst weiterlaufen
                    l.Ruhe = 0; l.Geschossen = false;
                    *(int*)(e + 0x9F4) = 3;                                                              // Angriffsauftrag beenden wie 0x18ECC2
                    *(int*)(e + 0x748) = 0;
                    *(short*)(e + 0x708) = 1;
                    *(short*)(e + 0x918) = 0;
                    *(int*)(e + 0x908) = 0;
                    Zurueck++;
                }
            }
            catch (Exception ex)
            {
                if (!_fehlerFern) { _fehlerFern = true; Plugin.Log.LogError("[o_recruit_ranged_fight] " + ex); }
            }
        }

        // 0x196280 weicht bei besetzter Zielkachel auf Nachbarn aus
        private static bool Nahe(int a, int b) => Math.Abs((short)a - (short)b) <= 4 && Math.Abs((a >> 16) - (b >> 16)) <= 4;

        private static bool Ziel(byte* e, int i, int sicht)
        {
            if (S(e, 0x8FE) > sicht) return false;
            if (S(e, 0x6E6) == 82 && S(e, 0xAA8) != 0) return false;                                     // wie 0x1789A9
            return _suche(new IntPtr(_b + EIN), i) != 0;
        }

        // Leerlauf-Zustände aus den Sprungtabellen; 2 (bzw. 3 beim Armbrustschützen) ist dort Laufen
        private static bool Ruht(int typ, short z) => typ == 23 ? z == 1 || z == 2 : z == 7 || z == 8 || z == 0xB;
    }
}
