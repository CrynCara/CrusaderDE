// ai_recruit_policy – Rekrutierungsanteile der KI (Verteidigung/Raub/Angriff/Ausfall), Bedingungsregeln, Verteidiger-Mix, Schonfrist.
// Eigener Nachbau der aic-tactics-Felder RecruitPolicy, RecruitProbSortie*, RecruitConditions, DefRecruitComposition, RecruitInitialDefenseMonths
// (nur Anleitung/Schema gelesen). Grundlage daten\261210_RE_Rekrutierung.md.
// Vanilla würfelt die Rolle PB+0x30F8 (0 Verteidigung, 1 Raub, 2 Angriff) einmal im Monat; Ausfalltruppen gehen immer vor.
// Hier: APIShared AiMarketEvents ruft uns direkt vor und nach 0x40740; je Gelegenheit wird unter den offenen Rollen gewürfelt.
// Ausfall-Anteil: die zwei Aufrufe 0x2AEB2/0x2AEBC sind je Spieler abschaltbar (AUSFMASKE), wir rufen 0x40430/0x40230 selbst.
// „Niemand“/Ausfall: PB+0x2B6C (freie Bauern) für den einen Aufruf auf 0 → 0x40740 steigt aus; danach zurück.
// Nur KIs mit dem lordjson-Block "aictactics" und RecruitPolicy = WeightedRoles (oder einem Ausfall-Anteil > 0) sind betroffen.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using APIShared.Economy;

namespace UcpDE
{
    internal static unsafe class KiRekruten
    {
        internal static int Gelegenheiten, Verteidigung, Raub, Angriff, Ausfall, Niemand, RegelTreffer, MixGesetzt, Alarm;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void AusfallFn(IntPtr ki, int spieler);
        private static AusfallFn _fern, _nah;
        private static int* _maske;
        private static bool _fehler, _gestartet;
        private static uint _zufall = 1;
        private static readonly string[] Stufen = { "Default", "Weak", "Strong" };   // PB+0x30F4: 0 normal, 1 schwach, 2 stark

        private sealed class Regel { public int Staerke = -1; public int Muss, Nicht; public readonly int[] Anteil = new int[4]; }   // Bits: 1 bedroht, 2 Angriff, 4 Verteidigung offen, 8 Waffen
        private sealed class Plan { public bool Gewichtet, Mix; public int Monate = -1; public readonly int[,] Grund = new int[3, 4]; public readonly List<Regel> Regeln = new List<Regel>(); }
        private static readonly Plan[] _plan = new Plan[9];

        internal static void Starten(IntPtr basis, long maskenZelle)
        {
            if (_gestartet) return;
            _gestartet = true;
            KiBurgring.Starten(basis);
            _maske = (int*)maskenZelle;
            _fern = (AusfallFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x40430), typeof(AusfallFn));
            _nah = (AusfallFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(KiBurgring.B + 0x40230), typeof(AusfallFn));
            Anmelden();
            KiTaktik.Geaendert += PlaeneLesen;
            SimTakt.Anmelden("kirekruten", KiTaktik.Takt, "ai_recruit_policy");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Anmelden()
        {
            if (!AiMarketEvents.TryRegister("xcara.ucpde", "recruit-policy", Begin, End, out var reg, out string grund))
            { Plugin.Log.LogError("[ai_recruit_policy] not registered: " + grund); return; }
            reg.SetEnabled(true);
            Plugin.Log.LogInfo("[ai_recruit_policy] registered with AI recruiting (APIShared AiMarketEvents).");
        }

        // ---- Konfiguration je KI
        private static byte* Aic(int p) { int c = *(int*)(KiBurgring.Spieler(p) + 0x2300); return c <= 0 ? null : KiBurgring.B + 0x404C950 + (long)(c - 1) * 0x5E4; }

        private static void PlaeneLesen()
        {
            int maske = 0;
            for (int p = 1; p <= 8; p++)
            {
                _plan[p] = null;
                var w = KiTaktik.Block(p);
                byte* a = w == null ? null : Aic(p);
                if (a == null) continue;
                var pl = new Plan();
                int Feld(string name, int sonst) => w.TryGetValue(name, out string t) && int.TryParse(t, out int v) ? v : sonst;
                int ausf = 0;
                for (int s = 0; s < 3; s++)
                {
                    pl.Grund[s, 0] = Feld("RecruitProbDef" + Stufen[s], *(int*)(a + 0x12C + s * 4));
                    pl.Grund[s, 1] = Feld("RecruitProbRaid" + Stufen[s], *(int*)(a + 0x138 + s * 4));
                    pl.Grund[s, 2] = Feld("RecruitProbAttack" + Stufen[s], *(int*)(a + 0x144 + s * 4));
                    pl.Grund[s, 3] = Feld("RecruitProbSortie" + Stufen[s], 0);
                    ausf += pl.Grund[s, 3];
                }
                pl.Gewichtet = w.TryGetValue("RecruitPolicy", out string pol) ? pol.Equals("WeightedRoles", StringComparison.OrdinalIgnoreCase) : ausf > 0;
                if (!pl.Gewichtet) continue;
                pl.Monate = Feld("RecruitInitialDefenseMonths", -1);   // -1 = Frist des Spiels
                pl.Mix = w.TryGetValue("DefRecruitComposition", out string mix) && mix.Equals("PreserveSlots", StringComparison.OrdinalIgnoreCase);
                if (!Regeln(w.TryGetValue("__roh", out string roh) ? roh : "", pl)) { Plugin.Log.LogWarning($"[ai_recruit_policy] player {p}: RecruitConditions invalid (four shares per line, sum 100) - recruiting stays as in the game."); continue; }
                bool gut = true;
                for (int s = 0; s < 3; s++) if (pl.Grund[s, 0] + pl.Grund[s, 1] + pl.Grund[s, 2] + pl.Grund[s, 3] <= 0) gut = false;
                if (!gut) { Plugin.Log.LogWarning($"[ai_recruit_policy] player {p}: no shares - recruiting stays as in the game."); continue; }
                _plan[p] = pl;
                maske |= 1 << p;
                Plugin.Log.LogInfo($"[ai_recruit_policy] player {p}: normal {Zeile(pl, 0)}, weak {Zeile(pl, 1)}, strong {Zeile(pl, 2)} (def/raid/attack/sortie), {pl.Regeln.Count} rules, grace period {(pl.Monate >= 0 ? pl.Monate + " months" : "as in the game")}{(pl.Mix ? ", defender mix" : "")}");
            }
            *_maske = maske;
        }
        private static string Zeile(Plan pl, int s) => pl.Grund[s, 0] + "/" + pl.Grund[s, 1] + "/" + pl.Grund[s, 2] + "/" + pl.Grund[s, 3];

        private static readonly Regex ZeileRx = new Regex("\\{\\s*(?:\"When\"\\s*:\\s*\\{(?<w>[^{}]*)\\}\\s*,?)?(?<a>[^{}]*)\\}", RegexOptions.Singleline);
        private static readonly Regex PaarRx = new Regex("\"(?<k>[A-Za-z]+)\"\\s*:\\s*\"?(?<v>[A-Za-z0-9]+)\"?");
        // "RecruitConditions": [ { "When": { "HomeUnderThreat": true }, "Defense": 65, "Raid": 0, "Attack": 10, "Sortie": 25 }, … ]
        private static bool Regeln(string roh, Plan pl)
        {
            var m = Regex.Match(roh, "\"RecruitConditions\"\\s*:\\s*\\[(?<l>[^\\]]*)\\]", RegexOptions.Singleline);
            if (!m.Success) return true;
            foreach (Match z in ZeileRx.Matches(m.Groups["l"].Value))
            {
                var r = new Regel();
                foreach (Match x in PaarRx.Matches(z.Groups["w"].Value))
                {
                    string k = x.Groups["k"].Value, v = x.Groups["v"].Value;
                    if (k == "Strength") { r.Staerke = Array.IndexOf(Stufen, v); if (r.Staerke < 0) return false; continue; }
                    int bit = k == "HomeUnderThreat" ? 1 : k == "AttackActive" ? 2 : k == "DefenseIncomplete" ? 4 : k == "EquipmentSurplus" ? 8 : 0;
                    if (bit == 0) return false;
                    if (v == "true") r.Muss |= bit; else r.Nicht |= bit;
                }
                int n = 0, summe = 0;
                foreach (Match x in PaarRx.Matches(z.Groups["a"].Value))
                {
                    int i = Array.IndexOf(new[] { "Defense", "Raid", "Attack", "Sortie" }, x.Groups["k"].Value);
                    if (i < 0 || !int.TryParse(x.Groups["v"].Value, out int v) || v < 0) return false;
                    r.Anteil[i] = v; n++; summe += v;
                }
                if (n != 4 || summe != 100 || pl.Regeln.Count >= 8) return false;
                pl.Regeln.Add(r);
            }
            return true;
        }

        // ---- je Rekrutierungsgelegenheit
        private static long Begin(AiMarketContext ctx)
        {
            if (ctx.Operation != AiMarketOperation.Recruitment) return 0;
            int p = ctx.PlayerId;
            if (p < 1 || p > 8) return 0;
            var pl = _plan[p];
            if (pl == null) return 0;
            try { return Gelegenheit(p, pl, ctx.ProfileRoot); }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[ai_recruit_policy] " + ex); } return 0; }
        }

        private static void End(AiMarketContext ctx, long token, bool completed, int rawResult)
        {
            if (token > 0 && ctx.PlayerId >= 1 && ctx.PlayerId <= 8) *(int*)(KiBurgring.Spieler(ctx.PlayerId) + 0x2B6C) = (int)(token - 1);
        }

        private static long Gelegenheit(int p, Plan pl, IntPtr ki)
        {
            byte* s = KiBurgring.Spieler(p), a = Aic(p);
            if (a == null) return 0;
            int staerke = *(int*)(s + 0x30F4);
            if (staerke < 0 || staerke > 2) staerke = 0;
            bool alarm = *(int*)(s + 0x38F0) > 0;
            if (!alarm && *(int*)(s + 0x30FC) + 1 < *(int*)(a + 0x168 + staerke * 4)) return 0;   // Intervall läuft noch
            int bauern = *(int*)(s + 0x2B6C);
            if (bauern <= 0 || *(int*)(s + 0x3974) == 0) return 0;                                 // keine Bauern / zu wenig Gold
            if (Gespart(p)) return 0;                                                              // KiAngriffDE spart gerade (Höhle 0x4085F)
            Gelegenheiten++;
            if (alarm) Alarm++;

            bool extrem = *(int*)(KiBurgring.B + 0x3665F28) == 3 && *(int*)(KiBurgring.B + 0x3669040) == 1 && *(int*)(KiBurgring.B + 0x3669048) == 2;
            int vertSoll = *(int*)(a + 0x174) * (alarm ? 4 : 1), raubSoll = *(int*)(a + 0x1A8) + *(int*)(s + 0x38F4);
            if (extrem) { if (!alarm) vertSoll = vertSoll * 4 / 3; raubSoll = raubSoll * 4 / 3; }
            bool vertOffen = *(int*)(s + 0x30E8) < vertSoll && *(int*)(a + 0x188) != 0;
            bool raubOffen = *(int*)(s + 0x30EC) < raubSoll && *(int*)(a + 0x1B0) != 0;
            bool angriffLaeuft = *(int*)(s + 0x2BA4) != 0;
            bool angriffOffen = !angriffLaeuft || KiAngriffProfil(p);
            int fernFehlt = AusfallFehlt(a, s, 0x150, 0x154, 0x393C, *(int*)(s + 0x3940) / 2), nahFehlt = AusfallFehlt(a, s, 0x158, 0x15C, 0x3944, 0);

            int fakten = (alarm ? 1 : 0) | (angriffLaeuft ? 2 : 0) | (vertOffen ? 4 : 0);
            var g = new int[4];
            for (int i = 0; i < 4; i++) g[i] = pl.Grund[staerke, i];
            foreach (var r in pl.Regeln)
            {
                if (((r.Muss | r.Nicht) & 8) != 0 && (fakten & 16) == 0) fakten |= 16 | (Waffenueberschuss(s, a, vertSoll) ? 8 : 0);
                if ((r.Staerke >= 0 && r.Staerke != staerke) || (fakten & r.Muss) != r.Muss || (fakten & r.Nicht) != 0) continue;
                r.Anteil.CopyTo(g, 0); RegelTreffer++;
                break;
            }
            if (vertOffen && *(int*)(KiBurgring.B + 0x3665F58) < (pl.Monate >= 0 ? pl.Monate * 800 : *(int*)(KiBurgring.B + 0x2F2CB))) g[1] = g[2] = 0;   // Schonfrist: erst verteidigen (Ausfall erlaubt)
            if (!vertOffen) g[0] = 0;
            if (!raubOffen) g[1] = 0;
            if (!angriffOffen) g[2] = 0;
            if (fernFehlt <= 0 && nahFehlt <= 0) g[3] = 0;

            int summe = g[0] + g[1] + g[2] + g[3], rolle = -1;
            if (summe > 0)
            {
                _zufall = (_zufall ^ (uint)(*(int*)(KiBurgring.B + 0x3665F58) * 31 + p)) * 1664525u + 1013904223u;
                int z = (int)((_zufall >> 8) % (uint)summe);
                for (rolle = 0; rolle < 3 && z >= g[rolle]; rolle++) z -= g[rolle];
            }
            switch (rolle)
            {
                case 0: Verteidigung++; if (pl.Mix) Mischen(p, s, a, vertSoll); break;
                case 1: Raub++; break;
                case 2: Angriff++; break;
                case 3: Ausfall++; (fernFehlt >= nahFehlt ? _fern : _nah)(ki, p); break;
                default: Niemand++; break;
            }
            if (rolle >= 0 && rolle <= 2) { *(int*)(s + 0x30F8) = rolle; return 0; }
            bauern = *(int*)(s + 0x2B6C);          // nach der Ausfalltruppe
            *(int*)(s + 0x2B6C) = 0;               // Hauptrekrutierung diesmal auslassen; End stellt es zurück
            return bauern + 1L;
        }

        private static int AusfallFehlt(byte* a, byte* s, int soll, int typ, int ist, int zuschlag)
        {
            int t = *(int*)(a + typ);
            return *(int*)(a + soll) < 0 || t <= 0 || t == 5 || t == 29 || t == 30 ? 0 : *(int*)(a + soll) + zuschlag - *(int*)(s + ist);
        }

        // Liste DefUnit1..8 (AIC+0x188) bis zum ersten leeren Eintrag: Plätze gleichmäßig, Rest vorn; PB+0x3100 auf einen Typ mit Fehlbestand
        private static void Mischen(int p, byte* s, byte* a, int soll)
        {
            int n = 0;
            while (n < 8 && *(int*)(a + 0x188 + n * 4) > 0) n++;
            if (n == 0) return;
            var plaetze = new Dictionary<int, int>();
            for (int i = 0; i < n; i++)
            {
                int t = *(int*)(a + 0x188 + i * 4);
                plaetze.TryGetValue(t, out int c);
                plaetze[t] = c + soll / n + (i < soll % n ? 1 : 0);
            }
            for (int i = 1, m = KiBurgring.EinheitenZahl; i < m; i++)
            {
                byte* e = KiBurgring.Einheit(i);
                int rolle = *(short*)(e + 0xA82);
                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x6EE) != p || (rolle != 1 && rolle != 4)) continue;
                int t = *(short*)(e + 0x6E6);
                if (t == 1) t = *(short*)(e + 0x922);
                if (plaetze.ContainsKey(t)) plaetze[t]--;
            }
            int ab = *(int*)(s + 0x3100);
            for (int k = 0; k < n; k++)
            {
                int i = (Math.Max(0, ab) + k) % n;
                if (plaetze[*(int*)(a + 0x188 + i * 4)] <= 0) continue;
                if (i != ab) { *(int*)(s + 0x3100) = i; MixGesetzt++; }
                return;
            }
        }

        // reicht ein kompletter Waffensatz über den offenen Verteidigerbedarf hinaus? (Rezepte 0x3219F0: je Typ 22–28 drei Waren + Pferd)
        private static bool Waffenueberschuss(byte* s, byte* a, int vertSoll)
        {
            int bedarf = Math.Max(0, vertSoll - *(int*)(s + 0x30E8));
            foreach (int ab in new[] { 0x188, 0x1B0 })
                for (int i = 0; i < 8; i++)
                {
                    int t = *(int*)(a + ab + i * 4);
                    if (t <= 0) break;
                    if (t < 22 || t > 27) continue;
                    int* rz = (int*)(KiBurgring.B + 0x3219F0 + (t - 22) * 16);
                    bool reicht = true, waffe = false;
                    for (int k = 0; k < 3; k++)
                        if (rz[k] > 0 && rz[k] < 25) { waffe = true; if (*(int*)(s + 0x4D0 + rz[k] * 4) <= bedarf) reicht = false; }
                    if (waffe && reicht) return true;
                }
            return false;
        }

        // KiAngriffDE-Profil ≠ Vanilla: dessen Reserve darf auch im Angriff rekrutieren
        private static Array _profile; private static System.Reflection.FieldInfo _art; private static bool _gesucht;
        // KiAngriffDE.Plugin.Sparsperre: Byte je Spieler, 1 = nicht rekrutieren. Unser Ausfall-Aufruf liefe sonst an dieser Sperre vorbei.
        private static System.Reflection.FieldInfo _spar; private static bool _sparGesucht;
        private static bool Gespart(int p)
        {
            if (!_sparGesucht)
            {
                _sparGesucht = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    _spar = asm.GetType("KiAngriffDE.Plugin")?.GetField("Sparsperre", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                    if (_spar != null) break;
                }
            }
            return _spar?.GetValue(null) is IntPtr z && z != IntPtr.Zero && ((byte*)z)[p] != 0;
        }

        private static bool KiAngriffProfil(int p)
        {
            if (!_gesucht)
            {
                _gesucht = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var f = asm.GetType("KiAngriffDE.Profile")?.GetField("JeSpieler", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                    if (f == null) continue;
                    _profile = f.GetValue(null) as Array;
                    _art = f.FieldType.GetElementType()?.GetField("Art");
                    break;
                }
            }
            if (_profile == null || _art == null || p >= _profile.Length) return false;
            object w = _profile.GetValue(p);
            return w != null && Convert.ToInt32(_art.GetValue(w)) != 0;
        }
    }
}
