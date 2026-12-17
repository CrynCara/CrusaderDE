// o_recruit_fight_through / o_attack_move – Nahkämpfer kämpfen sich durch.
// Idee wie UCP3 „Smarter Recruits“ (Teil Rekruten kämpfen sich zum Sammelpunkt durch) und „Attack Move“ (Teil Nahkämpfer auf
// Routen; Monsterfish_), eigene Umsetzung nach daten\261208_RE_Nahkampf_AttackMove.md (Abschnitte 5 und 6):
// Vanilla sucht für Nahkämpfer Gegner in 0x18C160 (Haltungsradius: Halten 0, Defensiv 5, Aggressiv 25 Kacheln), aber nur alle
// 64/128 Takte (Maske +0xA94), auf dem Rückweg vom Kampf zum Sammelpunkt gar nicht mehr (Zustand 0x65 statt 0x69), und auf
// Trupp-Routen schaltet der Trupp-Zähler +0x56 Wegpunkte weiter, auch während seine Leute kämpfen.
// o_recruit_fight_through: eigene Nahkämpfer mit Trupp-Haltung ≠ Halten in 0x69 (oder im Kampf von dort) prüfen alle 16 Takte
// (+0xA94 = 0x0F); kehren sie als 0x65 zum gemerkten Sammelpunkt zurück, wird daraus wieder 0x69 (kämpfen weiter).
// Spielerbefehl (anderes Laufziel) → Einheit raus. Maske danach wieder aus der Typtabelle 0x32BAD0.
// o_attack_move: Trupps menschlicher Spieler mit Route (+0x582 ≠ 0) und Haltung ≠ Halten: Nahkämpfer prüfen alle 16 Takte; solange
// gekämpft wird, bleibt der Trupp-Zähler +0x56 = 0 (kein Weiterschalten); danach läuft der Trupp den gemerkten Wegpunkt wieder an
// (SE IssueMoveHereCommand, bIsNewOrder 0, NoChange – Route, Index und Modus bleiben).
// C# im Simulationstakt, kein nativer Eingriff. Wie o_recruit_stance vorerst für den Einzelspieler gedacht.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using SHCDESE.API;
using SHCDESE.Interop.Enums;

namespace UcpDE
{
    internal static unsafe class Kampfmarsch
    {
        internal static int Umgestellt, Gehalten, Fortgesetzt;
        private const int EIN = 0x67E8400, TRUPP = 0x7CC6720, A94_TAB = 0x32BAD0;
        private static readonly HashSet<int> Nah = new HashSet<int> { 24, 25, 26, 27, 28, 37, 71, 73, 75, 78, 80, 84 };
        private static readonly HashSet<int> FernAnf = new HashSet<int> { 22, 23, 70, 72, 76, 81, 82 };
        private static readonly Dictionary<int, int> _sammel = new Dictionary<int, int>();   // UID → Sammelpunktziel (y<<16 | x)
        private static readonly HashSet<int> _schnell = new HashSet<int>();                  // Einheiten mit eigener Maske
        private static readonly Dictionary<int, int> _wache = new Dictionary<int, int>();    // Trupp-GlobalId → gemerkter Index
        private static byte* _b;
        private static bool _durch, _route, _fehler, _angemeldet;
        private static int _letzterTakt = int.MaxValue;

        internal static void Starten(IntPtr basis, bool durch, bool route)
        {
            _b = (byte*)basis;
            _durch |= durch; _route |= route;
            if (_angemeldet) return;
            _angemeldet = true;
            SimTakt.Anmelden("kampfmarsch", Takt, durch ? "o_recruit_fight_through" : "o_attack_move");
        }

        private static short S(byte* p, int o) => *(short*)(p + o);
        private static bool IstKi(int p) => p >= 1 && p <= 8 && *(int*)(_b + 0x8574C44 + p * 4) > 0;

        private static void Takt(int takt)
        {
            try
            {
                if (takt < _letzterTakt) { _sammel.Clear(); _schnell.Clear(); _wache.Clear(); }
                _letzterTakt = takt;
                byte* ein = _b + EIN;
                int n = Math.Min(*(int*)ein, 0x4000);
                var mitglieder = _route ? new Dictionary<int, List<int>>() : null;
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    int uid = *(int*)(e + 0x6F0);
                    int typ = S(e, 0x6E6);
                    if (S(e, 0x6E4) != 2 || S(e, 0x8F8) != 0) { _sammel.Remove(uid); _schnell.Remove(uid); continue; }
                    int t = S(e, 0x930);
                    if (t <= 0) continue;
                    if (mitglieder != null) { if (!mitglieder.TryGetValue(t, out var l)) mitglieder[t] = l = new List<int>(); l.Add(i); }
                    if (!Nah.Contains(typ) || IstKi(S(e, 0x6EE))) continue;
                    byte* tr = _b + TRUPP + (long)t * 0x688;
                    short haltung = S(tr, 0x634);
                    short z = S(e, 0x918);
                    int ziel = (S(e, 0x746) << 16) | (ushort)S(e, 0x744);
                    bool kampf = z == 0x6A || (z == 0x65 && (S(e, 0x99E) != 0 || *(int*)(e + 0x748) != 0));
                    bool aktiv = false;
                    if (_durch)
                    {
                        if (z == 0x69 && S(e, 0x99E) == 0 && *(int*)(e + 0x748) == 0) { _sammel[uid] = ziel; aktiv = haltung != 0; }
                        else if (_sammel.TryGetValue(uid, out int sp))
                        {
                            bool rueck = z == 0x65 && !kampf && ziel == sp;
                            if (rueck && haltung != 0) { *(short*)(e + 0x918) = 0x69; aktiv = true; Umgestellt++; }
                            else if (kampf) aktiv = haltung != 0;
                            else if (z != 0x69) _sammel.Remove(uid);
                        }
                    }
                    if (_route && !aktiv && haltung != 0 && S(tr, 0x582) != 0 && (z == 0x65 || kampf)) aktiv = true;
                    if (aktiv) { if (*(int*)(e + 0xA94) != 0x0F) { *(int*)(e + 0xA94) = 0x0F; _schnell.Add(uid); } }
                    else if (_schnell.Remove(uid)) *(int*)(e + 0xA94) = *(int*)(_b + A94_TAB + typ * 4);
                }
                if (mitglieder != null) Routen(mitglieder);
            }
            catch (Exception ex)
            {
                if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_recruit_fight_through/o_attack_move] " + ex); }
            }
        }

        private static void Routen(Dictionary<int, List<int>> mitglieder)
        {
            foreach (var kv in mitglieder)
            {
                int t = kv.Key;
                byte* tr = _b + TRUPP + (long)t * 0x688;
                if (S(tr, 0x582) == 0 || S(tr, 0x634) == 0 || IstKi(*(int*)(tr + 0x2C))) continue;
                int gid = *(int*)(tr + 0x34);
                int anf = S(tr, 0x5A);
                if (anf <= 0 || anf >= 0x4000) continue;
                byte* a = _b + EIN + (long)anf * 0x490;
                bool kampf = S(a, 0x8FE) <= (FernAnf.Contains(S(a, 0x6E6)) ? 0x1B0 : 0x60);
                bool alleStehen = true;
                foreach (int u in kv.Value)
                {
                    byte* e = _b + EIN + (long)u * 0x490;
                    short z = S(e, 0x918);
                    if (z == 0x6A || (z == 0x65 && (S(e, 0x99E) != 0 || *(int*)(e + 0x748) != 0)) || S(e, 0x9F4) == 4) kampf = true;
                    if (!(S(e, 0x74E) == 0 && (S(e, 0x8EC) == 0 || (S(e, 0x71C) == S(e, 0x744) && S(e, 0x71E) == S(e, 0x746))))) alleStehen = false;
                }
                if (kampf) { *(short*)(tr + 0x56) = 0; _wache[gid] = S(tr, 0x5DC); Gehalten++; continue; }
                if (!_wache.TryGetValue(gid, out int idx) || !alleStehen) continue;
                _wache.Remove(gid);
                if (idx != S(tr, 0x5DC) || idx < 0 || idx > 9) continue;
                short px = S(tr, 0x5B4 + idx * 4), py = S(tr, 0x5B6 + idx * 4);
                if (Math.Max(Math.Abs(S(a, 0x71C) - px), Math.Abs(S(a, 0x71E) - py)) <= 2) continue;
                *(short*)(tr + 0x56) = 0;
                GameTribeManagerAPI.Instance.IssueMoveHereCommand(t, px, py, false, 0, TribeMoveType.NoChange);
                Fortgesetzt++;
            }
        }
    }
}
