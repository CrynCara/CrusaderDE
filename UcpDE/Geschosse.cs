// o_projectile_modifier – Geschosse je Einheitentyp: Munition tauschen, Salven, Streuung, nur für KI (Stufe 1).
// Idee wie UCP3-Store „projectileModifier/Custom Projectiles“ (Monsterfish/Krarilotus, nur Beschreibung gelesen); eigene Umsetzung über
// SE ProjectileR3EventHooks.OnProjectileSpawn. Reichweiten bleiben beim SE/Tweaker (RebalanceDE) und werden hier nicht angefasst.
// Datei BepInEx\config\xcara.ucpde.geschosse.txt, eine Zeile je Einheitentyp, z. B.
//   Typ=22; Salve=3; Streuung=2; Munition=7; NurKI=0
// Typ = Einheitentyp (eChimps, z. B. 22 Bogen, 23 Armbrust, 70 arab. Bogen, 72 Schleuderer); Munition = ProjectileType (0 = unverändert,
// 1 Pfeil, 7 Bolzen, …); Salve = Geschosse je Schuss (1 = Vanilla); Streuung = Zufallsversatz der Zusatzgeschosse in Kacheln;
// NurKI = 1 → nur Einheiten von KI-Spielern. Stufe 2: Nachladen = Prozent der Nachladezeit, Turm = Prozent auf erhöhter Stellung, Halten = 1 → Feuer halten.
// Stufe 3: Steht / Laeuft (bis 20 Takte nach der letzten Bewegung) / Mauer (auf Mauer, Turm, Torhaus) = eigene Prozentwerte, Vorrang Mauer > Turm >
// Steht/Laeuft > Nachladen; 0 = Feuer halten. KuhMunition/KuhSalve für Katapult-Kühe (Geschoss 23; Munition/Salve gelten für Kühe nicht).
// GegenTyp = <Zieltyp>:<Munition>,… Munition nach Ziel. Vorliebe = <Zieltyp>:<Kacheln>,… Zielvorliebe (GeschossZiele.cs). Die Datei wird alle 10 s auf Änderungen geprüft.
// Die Zusatzgeschosse entstehen im Post des Ereignisses über GameProjectileManagerAPI.CreateProjectile (Rekursionssperre);
// der Versatz ist deterministisch (aus Ziel, Quelle und Zähler), damit Mehrspieler-Rechner dasselbe Ergebnis haben.
using System;
using System.Collections.Generic;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Projectiles;
using SHCDESE.Interop.Enums;

namespace UcpDE
{
    internal static unsafe class Geschosse
    {
        internal static int Schuesse, Extra, Getauscht;
        internal sealed class Regel
        {
            public int Munition, Salve = 1, Streuung, NurKI, KuhMunition, KuhSalve = 1;
            public int Nachladen = -1, Turm = -1, Steht = -1, Laeuft = -1, Mauer = -1, Halten;   // Prozent, −1 = nicht gesetzt, 0 = Feuer halten
            public Dictionary<int, int> Vorliebe, GegenTyp;
            public bool Takte => Nachladen >= 0 || Turm >= 0 || Steht >= 0 || Laeuft >= 0 || Mauer >= 0 || Halten != 0;
        }
        internal static Dictionary<int, Regel> Regeln => _regeln;
        internal static readonly Dictionary<int, int> JeZiel = new Dictionary<int, int>();   // Einheitenindex·1000 + Zieltyp → Schüsse (für Tests)
        internal static int LetzterExtraTyp;   // Geschossart des letzten Zusatzgeschosses (für Tests)
        private static readonly Dictionary<int, long> _ort = new Dictionary<int, long>();
        private static readonly Dictionary<int, int> _bewegt = new Dictionary<int, int>();
        private static int _letzterTakt;
        internal static int Gehalten;
        internal static long Dauer4Summe, Dauer4Anzahl;   // Länge abgeschlossener Nachlade-Abschnitte (Ticks), für Tests
        private static readonly Dictionary<int, int> _start = new Dictionary<int, int>(), _soll = new Dictionary<int, int>();
        internal static bool Diagnose = false;
        internal static readonly Dictionary<int, int> JeEinheit = new Dictionary<int, int>();   // Einheitenindex → Schüsse (für Tests)
        private static readonly SortedDictionary<int, int> _hist = new SortedDictionary<int, int>();
        private static readonly Dictionary<int, int> _alt = new Dictionary<int, int>(), _rest = new Dictionary<int, int>();
        private static Dictionary<int, Regel> _regeln = new Dictionary<int, Regel>();
        private static byte* _b;
        private static bool _eigen, _fehler;
        private static string _datei;
        private static DateTime _zeit, _naechste;
        private static int _zaehler;

        internal static void Starten(IntPtr basis)
        {
            _b = (byte*)basis;
            Lesen();
            ProjectileR3EventHooks.OnProjectileSpawn.Observable.Subscribe(Ereignis);
            SimTakt.Anmelden("geschosse", Takt, "o_projectile_modifier");
            Plugin.Log.LogInfo($"[o_projectile_modifier] active ({_regeln.Count} rules).");
        }

        private static void Lesen()
        {
            try
            {
                if (_datei == null) _datei = Namen.Datei(BepInEx.Paths.ConfigPath, "xcara.ucpde.projectiles.txt", "xcara.ucpde.geschosse.txt");
                if (!System.IO.File.Exists(_datei)) { if (_regeln.Count > 0) { _regeln = new Dictionary<int, Regel>(); GeschossZiele.Bauen(); } _zeit = default; return; }
                var z = System.IO.File.GetLastWriteTimeUtc(_datei);
                if (z == _zeit) return;
                _zeit = z;
                var neu = new Dictionary<int, Regel>();
                foreach (string zeile in System.IO.File.ReadAllLines(_datei))
                {
                    string l = zeile.Trim();
                    if (l.Length == 0 || l.StartsWith("#")) continue;
                    int typ = 0; var r = new Regel();
                    foreach (string teil in l.Split(';'))
                    {
                        int i = teil.IndexOf('=');
                        if (i <= 0) continue;
                        string feld = Namen.Feld(teil.Substring(0, i).Trim().ToLowerInvariant()), text = teil.Substring(i + 1).Trim();
                        if (feld == "vorliebe") { r.Vorliebe = Paare(text); continue; }
                        if (feld == "gegentyp") { r.GegenTyp = Paare(text); continue; }
                        if (!int.TryParse(text, out int n)) continue;
                        switch (feld)
                        {
                            case "typ": typ = n; break; case "munition": r.Munition = n; break; case "salve": r.Salve = Math.Max(1, Math.Min(10, n)); break;
                            case "streuung": r.Streuung = Math.Max(0, Math.Min(10, n)); break; case "nurki": r.NurKI = n; break;
                            case "nachladen": r.Nachladen = Prozent(n); break; case "turm": r.Turm = Prozent(n); break;
                            case "steht": r.Steht = Prozent(n); break; case "laeuft": r.Laeuft = Prozent(n); break; case "mauer": r.Mauer = Prozent(n); break;
                            case "kuhmunition": r.KuhMunition = n; break; case "kuhsalve": r.KuhSalve = Math.Max(1, Math.Min(10, n)); break;
                            case "halten": r.Halten = n; break;
                        }
                    }
                    if (typ > 0) neu[typ] = r;
                }
                _regeln = neu;
                GeschossZiele.Bauen();
                Plugin.Log.LogInfo($"[o_projectile_modifier] {neu.Count} rules read from {_datei}.");
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[o_projectile_modifier] File: " + ex.Message); }
        }

        private static int Prozent(int n) => n < 0 ? -1 : n == 0 ? 0 : Math.Max(10, Math.Min(1000, n));

        // „37:3,30:5“ → Einheitentyp → Wert
        private static Dictionary<int, int> Paare(string text)
        {
            var d = new Dictionary<int, int>();
            foreach (string t in text.Split(','))
            {
                var q = t.Split(':');
                if (q.Length == 2 && int.TryParse(q[0].Trim(), out int typ) && int.TryParse(q[1].Trim(), out int wert) && typ > 0) d[typ] = wert;
            }
            return d.Count > 0 ? d : null;
        }

        // Stellung der Einheit: in den letzten 20 Takten bewegt? (Weltposition +0x70E/+0x710)
        private static bool Laeuft(byte* e, int uid, int takt)
        {
            long ort = ((long)*(short*)(e + 0x70E) << 16) | (ushort)*(short*)(e + 0x710);
            bool bekannt = _ort.TryGetValue(uid, out long alt);
            if (!bekannt || alt != ort) { _ort[uid] = ort; if (bekannt) _bewegt[uid] = takt; }
            return _bewegt.TryGetValue(uid, out int wann) && takt - wann < 20;
        }

        // Auf Mauer, Turm oder Torhaus: Mauer-Kachel bzw. Gebäude 40–47/74–78 und deutlich über dem Grund (Grundhöhe 0x4E2B870).
        private static bool AufMauer(byte* e)
        {
            int k = *(int*)(e + 0x72C);
            if (k <= 0 || k >= 800 * 800 || *(short*)(e + 0x712) <= _b[0x4E2B870 + k] + 8) return false;
            if ((*(int*)(_b + 0x48F71B0 + k * 4L) & 0x100) != 0) return true;
            int g = *(short*)(_b + 0x4B6AA50 + k * 2L);
            if (g <= 0) return false;
            int t = *(short*)(_b + 0x64CCBB0 + g * 0x32CL + 0x12E);
            return (t >= 40 && t <= 47) || (t >= 74 && t <= 78);
        }

        // Stufe 2 – Feuerintervall (daten±209_RE_Feuerintervall.md): kein Nachlade-Zähler, der Abstand ist die Schuss-Animation.
        // Zustand +0x918 (Pferdebogen: Unterzustand +0xA7C) 4 = Nachladen; Schrittindex +0x908, Schrittuhr +0x694/+0x698.
        // Nachladen = Prozent der Schrittdauer im Nachlade-Zustand (100 = Vanilla, 200 = doppelt so lang; Schrittdauer +0x69C wird
        // je Takt auf (Original+1)·Prozent/100−1 gesetzt). Einfrieren von Schritt/Uhr warf die Schützen aus dem Ablauf (U71 FIRE10).
        // Turm = eigener Prozentwert, wenn +0x9E2 = 1 (Schütze deutlich höher als das Ziel); Halten = 1 → Schrittdauer 30000 (Feuer halten).
        private static void Takt(int takt)
        {
            if (takt < _letzterTakt) { _alt.Clear(); _rest.Clear(); _start.Clear(); _soll.Clear(); _ort.Clear(); _bewegt.Clear(); }   // neue Mission
            _letzterTakt = takt;
            if (takt % 100 == 0 && DateTime.UtcNow >= _naechste) { _naechste = DateTime.UtcNow.AddSeconds(10); Lesen(); }
            if (_regeln.Count == 0) return;
            try
            {
                if (takt % 20 == 0) GeschossZiele.Pruefen();
                byte* ein = _b + 0x67E8400;
                int n = Math.Min(*(int*)ein, 0x4000);
                for (int i = 1; i < n; i++)
                {
                    byte* e = ein + (long)i * 0x490;
                    if (*(short*)(e + 0x6E4) != 2) continue;
                    int typ = *(short*)(e + 0x6E6);
                    if (!_regeln.TryGetValue(typ, out var r) || !r.Takte) continue;
                    int uid = *(int*)(e + 0x6F0);
                    if (r.NurKI != 0) { int p = *(short*)(e + 0x6EE); if (!(p >= 1 && p <= 8 && *(int*)(_b + 0x8574C44 + p * 4) > 0)) continue; }
                    bool laeuft = (r.Steht >= 0 || r.Laeuft >= 0) && Laeuft(e, uid, takt);
                    int z = typ == 74 ? *(short*)(e + 0xA7C) : *(short*)(e + 0x918);
                    if (Diagnose) { long key = ((long)z << 16) | (uint)(*(int*)(e + 0x908) & 0xFFFF); _hist.TryGetValue(z, out int hz); _hist[z] = hz + 1; }
                    _alt.TryGetValue(uid, out int vorher);
                    _alt[uid] = z;
                    if (z != 4)
                    {
                        if (vorher == 4 && _start.TryGetValue(uid, out int st)) { Dauer4Summe += takt - st; Dauer4Anzahl++; }
                        // Das Spiel setzt +0x69C nicht in jedem Folgezustand neu (FIRE15: Schützen hingen danach in 101) → Original zurück.
                        if (vorher == 4 && _rest.TryGetValue(uid, out int o) && _soll.TryGetValue(uid, out int sl) && *(int*)(e + 0x69C) == sl) *(int*)(e + 0x69C) = o;
                        _rest.Remove(uid); _start.Remove(uid); _soll.Remove(uid); continue;
                    }
                    if (vorher != 4 || !_rest.ContainsKey(uid))
                    {
                        _start[uid] = takt;
                        _soll.Remove(uid);
                        Gehalten++;
                    }
                    // Das Spiel schreibt die Schrittdauer im Nachlade-Zustand jeden Takt neu; beim Eintritt steht noch der Wert des alten Zustands da.
                    if (!_rest.ContainsKey(uid) || !_soll.TryGetValue(uid, out int gesetzt) || *(int*)(e + 0x69C) != gesetzt) _rest[uid] = *(int*)(e + 0x69C);
                    int orig = _rest[uid];
                    int pct = r.Nachladen, lage = laeuft ? r.Laeuft : r.Steht;
                    if (lage >= 0) pct = lage;
                    if (r.Turm >= 0 && *(short*)(e + 0x9E2) == 1) pct = r.Turm;
                    if (r.Mauer >= 0 && AufMauer(e)) pct = r.Mauer;
                    if (r.Halten != 0) pct = 0;
                    if (pct < 0) pct = 100;
                    int soll = pct == 0 ? 30000 : Math.Max(0, (orig + 1) * pct / 100 - 1);
                    *(int*)(e + 0x69C) = soll;
                    _soll[uid] = soll;
                }
                if (Diagnose && takt % 500 == 0 && _hist.Count > 0) { Plugin.Log.LogInfo("[o_projectile_modifier] States: " + string.Join(" ", System.Linq.Enumerable.Select(_hist, kv => kv.Key + ":" + kv.Value))); _hist.Clear(); }
                if (takt % 2000 == 0 && _alt.Count > 4000) { _alt.Clear(); _rest.Clear(); _start.Clear(); _soll.Clear(); _ort.Clear(); _bewegt.Clear(); }
                if (takt % 2000 == 0 && JeZiel.Count > 4000) JeZiel.Clear();
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_projectile_modifier] Tick: " + ex); } }
        }

        private static Regel Fuer(int einheit, out int typ)
        {
            typ = 0;
            if (einheit <= 0 || einheit >= 0x4000) return null;
            byte* e = _b + 0x67E8400 + (long)einheit * 0x490;
            if (*(short*)(e + 0x6E4) != 2) return null;
            typ = *(short*)(e + 0x6E6);
            if (!_regeln.TryGetValue(typ, out var r)) return null;
            int p = *(short*)(e + 0x6EE);
            if (r.NurKI != 0 && !(p >= 1 && p <= 8 && *(int*)(_b + 0x8574C44 + p * 4) > 0)) return null;
            return r;
        }

        // Typ der beschossenen Einheit: aus dem Ereignis, sonst (Katapult/Mange übergeben 0) das Ziel des Schützen (+0x99C, UID +0x6F8)
        private static int ZielTyp(ProjectileSpawnEventArgs e)
        {
            byte* s = _b + 0x67E8400 + (long)e.SourceUnitId * 0x490;
            int z = e.AttackedUnitId;
            if (z <= 0) { z = *(short*)(s + 0x99C); if (z <= 0 || z >= 0x4000 || *(int*)(_b + 0x67E8400 + (long)z * 0x490 + 0x6F0) != *(int*)(s + 0x6F8)) return 0; }
            return z < 0x4000 ? *(short*)(_b + 0x67E8400 + (long)z * 0x490 + 0x6E6) : 0;
        }

        private static void Ereignis(ProjectileSpawnEventArgs e)
        {
            if (_eigen) return;
            try
            {
                if (DateTime.UtcNow >= _naechste) { _naechste = DateTime.UtcNow.AddSeconds(10); Lesen(); }
                if (_regeln.Count == 0) return;
                var r = Fuer(e.SourceUnitId, out int typ);
                if (r == null) return;
                // Der Original-Typ steht auch im Post (das SE legt dafür neue Werte an) → Munition hier für beide Phasen bestimmen.
                bool kuh = (int)e.ProjectileType == 23;
                int munition = kuh ? r.KuhMunition : r.Munition, salve = kuh ? r.KuhSalve : r.Salve, ziel = ZielTyp(e);
                if (!kuh && r.GegenTyp != null && ziel > 0 && r.GegenTyp.TryGetValue(ziel, out int gegen)) { munition = gegen; if (gegen == 23) salve = r.KuhSalve; }
                if (e.Phase == EventHookPhase.Pre)
                {
                    if (munition > 0 && (int)e.ProjectileType != munition) { e.ProjectileType = (ProjectileType)munition; Getauscht++; }
                    return;
                }
                Schuesse++;
                JeEinheit.TryGetValue(e.SourceUnitId, out int je); JeEinheit[e.SourceUnitId] = je + 1;
                JeZiel.TryGetValue(e.SourceUnitId * 1000 + ziel, out int jz); JeZiel[e.SourceUnitId * 1000 + ziel] = jz + 1;
                if (salve <= 1) return;
                var art = munition > 0 ? (ProjectileType)munition : e.ProjectileType;
                _eigen = true;
                try
                {
                    for (int k = 1; k < salve; k++)
                    {
                        int h = (e.TargetWorldTileX * 73856093) ^ (e.TargetWorldTileY * 19349663) ^ (e.SourceUnitId * 83492791) ^ (++_zaehler * 2654435);
                        int s = r.Streuung * 8;
                        int dx = s > 0 ? (int)((uint)h % (uint)(2 * s + 1)) - s : 0;
                        int dy = s > 0 ? (int)(((uint)h >> 12) % (uint)(2 * s + 1)) - s : 0;
                        long id = GameProjectileManagerAPI.Instance.CreateProjectile(e.SourceUnitId, e.PlayerSourceId, e.SourceWorldTileX, e.SourceWorldTileY, e.SourceElevation,
                            e.TargetWorldTileX + dx, e.TargetWorldTileY + dy, e.TargetElevation, art, e.AttackedUnitId);
                        if (id > 0) { Extra++; LetzterExtraTyp = (int)art; }
                    }
                }
                finally { _eigen = false; }
            }
            catch (Exception ex) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[o_projectile_modifier] " + ex); } }
        }
    }
}
