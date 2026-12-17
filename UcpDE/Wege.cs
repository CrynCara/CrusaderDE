// Wege – Nachbau von „Smarter Pathing“ (nur Beschreibung/README gelesen), vier Funktionen:
//
// o_worker_unstuck: Arbeiter, die auf ihrem Weg festhängen. 0x1855A0 (Einheit laufen lassen) prüft bei gesperrtem Schritt nur die
//   Gebiete (0xE2610); gelten sie als verbunden, scheitert aber die Wegsuche (0x196280 → 0), wartet die Einheit 40 Schritte
//   (+0xA4C, 0x185FA8) und versucht es endlos wieder; dasselbe mit wachsender Wartezeit bei 0x185714. Hooks an beiden Stellen:
//   in der Pause (Zustand 0x79) gilt der Arbeiter als angekommen und sucht sich ein anderes Gebäude oder geht arbeiten (0x185430);
//   auf dem Arbeitsweg wird er nach [Wege] ArbeiterVersuche Fehlschlägen hintereinander ausgeblendet – mit demselben Zustand 0x6E, den das
//   Spiel bei unerreichbarem Ziel selbst setzt (0x185F4B); das Gebäude bekommt einen neuen Arbeiter.
// o_path_rebuild_limit: scheitert nach geglückter Suche das Zurückverfolgen des Weges (0xE1640), baut das Spiel bei 0xE1BE3 das ganze
//   Wegnetz neu (0xDAA50 + 0xE49D0 erzwungen). Hook 0xE1BFB: höchstens alle [Wege] NeuaufbauTakte, sonst nur „kein Weg“.
// u_assassins_resume: Mauerklettern steckt in einem Merker der Wegsuche (0x60AD6E8), den nur der Befehl an einen reinen
//   Assassinentrupp setzt; nach dem Nahkampf (0x1976C0) läuft die Suche ohne ihn und scheitert. Hook 0x196379: ein Assassine merkt sich
//   das Ziel eines Kletterbefehls, jede spätere Suche zum selben Ziel klettert wieder. Hook 0x185EC9: bei gesperrtem Schritt sucht er neu,
//   statt ewig zu warten.
// u_assassins_shortcut: in DE gehen Assassinen im selben Gebiet immer zu Fuß (0xF4ACF) und klettern nur, wenn die Fußsuche an ihrer
//   Rechengrenze scheitert. Hook: ab [Wege] KletternAbSchritten wird auch die Kletterroute gesucht und genommen, wenn sie mindestens
//   KletternErsparnis % kürzer ist (Schrittzahl = Entfernungskarte 0x5225B10 am Ziel).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Wege
    {
        internal static int Befreit, Ersetzt, Fehlschlaege, Neuaufbauten, Gebremst, Gemerkt, Geklettert, Kurz, Lang;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void HaengtFn(int einheit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BremsFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ZielFn(int einheit, int x, int y);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WeiterFn(int einheit);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SuchFn(IntPtr pf, int xa, int ya, int xz, int yz, int grenze, int null7);
        private static HaengtFn _haengt; private static BremsFn _brems; private static ZielFn _ziel; private static WeiterFn _weiter;
        private static SuchFn _wegwahl, _zuFuss, _klettern;
        private static ConfigEntry<bool> _pause, _arbeit, _log;
        private static ConfigEntry<int> _versuche, _abstand, _ab, _ersparnis;
        private const long EIN = 0x67E8400, GEB = 0x64CCBB0, KLETTER = 0x60AD6E8;
        private sealed class Stau { public int Uid, Ort, Ziel, Zahl, Takt; }
        private sealed class Auftrag { public int Uid, X, Y; }
        private static readonly Dictionary<int, Stau> _stau = new Dictionary<int, Stau>();
        private static readonly Dictionary<int, Auftrag> _auftrag = new Dictionary<int, Auftrag>();
        private static byte* _b;
        private static int _takt, _letzter = int.MinValue, _zeilen;
        private static bool _fehler, _angemeldet;

        private static void Basis(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            if (_log == null) _log = cfg.Bind("Paths", "Log", false, "Paths: write freed/replaced workers, throttled rebuilds and assassins to the log (max 200 lines).");
            if (!_angemeldet) { _angemeldet = true; SimTakt.Anmelden("wege", Takt, "wege"); }
        }
        private static void L(string s) { if (_log.Value && _zeilen++ < 200) Plugin.Log.LogInfo("[wege] " + s); }
        private static void Fehler(Exception e) { if (!_fehler) { _fehler = true; Plugin.Log.LogError("[wege] " + e); } }
        private static byte* Einheit(int i) => _b + EIN + (long)i * 0x490;
        private static void Setzen(long zelle, Delegate d) => *(long*)zelle = Marshal.GetFunctionPointerForDelegate(d).ToInt64();

        // neue Mission oder geladener Spielstand (Takt springt): nichts aus dem alten Spiel übernehmen
        private static void Takt(int takt)
        {
            if (takt < _takt || takt > _takt + 200) { _stau.Clear(); _auftrag.Clear(); _letzter = int.MinValue; }
            _takt = takt;
        }

        internal static void ArbeiterStarten(IntPtr basis, long zelle, ConfigFile cfg)
        {
            Basis(basis, cfg);
            _pause = cfg.Bind("Paths", "WorkerBreak", true, "o_worker_unstuck: workers who find no path during their break pick another building or go back to work.");
            _arbeit = cfg.Bind("Paths", "ReplaceWorkers", true, "o_worker_unstuck: workers who find no path on the way to work are replaced by new ones.");
            _versuche = cfg.Bind("Paths", "WorkerTries", 5, new ConfigDescription("o_worker_unstuck: failures in a row until the worker is replaced.", new AcceptableValueRange<int>(1, 50)));
            _haengt = Haengt; Setzen(zelle, _haengt);
        }
        internal static void NeuaufbauStarten(IntPtr basis, long zelle, ConfigFile cfg)
        {
            Basis(basis, cfg);
            _abstand = cfg.Bind("Paths", "RebuildTicks", 200, new ConfigDescription("o_path_rebuild_limit: minimum interval (ticks) between two full recalculations of the path network after a failed path.", new AcceptableValueRange<int>(10, 5000)));
            _brems = Bremsen; Setzen(zelle, _brems);
        }
        internal static void AssassinenStarten(IntPtr basis, long zielZelle, long weiterZelle, ConfigFile cfg)
        {
            Basis(basis, cfg);
            _ziel = Ziel; _weiter = Weiter;
            Setzen(zielZelle, _ziel); Setzen(weiterZelle, _weiter);
        }
        internal static void AbkuerzungStarten(IntPtr basis, long zelle, ConfigFile cfg)
        {
            Basis(basis, cfg);
            _ab = cfg.Bind("Paths", "ClimbFromSteps", 30, new ConfigDescription("u_assassins_shortcut: shorter walking paths are always walked.", new AcceptableValueRange<int>(1, 800)));
            _ersparnis = cfg.Bind("Paths", "ClimbSavingPercent", 25, new ConfigDescription("u_assassins_shortcut: the path over the wall must be this many percent shorter.", new AcceptableValueRange<int>(0, 90)));
            _zuFuss = (SuchFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xDA590), typeof(SuchFn));
            _klettern = (SuchFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(_b + 0xD9C40), typeof(SuchFn));
            _wegwahl = Wegwahl; Setzen(zelle, _wegwahl);
        }

        // 0x185FA8 / 0x185714: die Wegsuche der Einheit i ist gerade gescheitert, das Spiel würde warten und es wieder versuchen
        private static void Haengt(int i)
        {
            try
            {
                if (i <= 0 || i >= 0x4000) return;
                byte* e = Einheit(i);
                int p = *(short*)(e + 0x6EE), z = *(short*)(e + 0x918);
                // +0x984 ≠ 0: Truppen (das Spiel lässt sie bei unerreichbarem Ziel stehen), 55 = Lord, +0x8FC ≠ 0: Sonderfälle wie in 0x185ED9
                if (*(short*)(e + 0x6E4) != 2 || *(short*)(e + 0x8F8) != 0 || *(e + 0x984) != 0 || *(short*)(e + 0x8FC) != 0 || *(short*)(e + 0x6E6) == 55 || p < 1 || p > 8 || z == 0x6E) return;
                Fehlschlaege++;
                if (z == 0x79)
                {
                    if (!_pause.Value) return;
                    // wie die Ankunft bei 0x185CAF: steht, Ziel = Standort; 0x185430 sucht dann ein neues Gebäude oder beendet die Pause
                    *(int*)(e + 0x752) = 0; *(short*)(e + 0x92A) = 0; *(short*)(e + 0x8EC) = 0; *(int*)(e + 0x74E) = 0x80000;
                    *(short*)(e + 0x744) = *(short*)(e + 0x71C); *(short*)(e + 0x746) = *(short*)(e + 0x71E);
                    *(int*)(e + 0xAD0) = 0; *(int*)(e + 0xAD4) = 0;
                    Befreit++;
                    L($"worker {i} (type {*(short*)(e + 0x6E6)}, player {p}) has no path during break – break target discarded");
                    return;
                }
                if (!_arbeit.Value || !HatArbeit(e, p)) return;
                int uid = *(int*)(e + 0x6F0), ort = *(int*)(e + 0x72C), ziel = (*(ushort*)(e + 0x746) << 16) | *(ushort*)(e + 0x744);
                if (!_stau.TryGetValue(i, out Stau s) || s.Uid != uid || s.Ort != ort || s.Ziel != ziel || _takt - s.Takt > 800)
                    _stau[i] = s = new Stau { Uid = uid, Ort = ort, Ziel = ziel };
                s.Zahl++; s.Takt = _takt;
                if (s.Zahl < _versuche.Value) return;
                _stau.Remove(i);
                *(short*)(e + 0x918) = 0x6E; *(short*)(e + 0x920) = 0;
                Ersetzt++;
                L($"worker {i} (type {*(short*)(e + 0x6E6)}, player {p}) at {*(short*)(e + 0x71C)},{*(short*)(e + 0x71E)} finds no path to {(short)ziel},{ziel >> 16} – is replaced");
            }
            catch (Exception ex) { Fehler(ex); }
        }

        // eigenes Gebäude +0x990 steht noch (GlobalId +0x9C0)
        private static bool HatArbeit(byte* e, int p)
        {
            int g = *(short*)(e + 0x990);
            if (g <= 0 || g >= *(int*)(_b + GEB + 0x50)) return false;
            byte* gb = _b + GEB + (long)g * 0x32C;
            return *(short*)(gb + 0x12C) == 2 && *(short*)(gb + 0x132) == p && *(int*)(gb + 0x134) == *(int*)(e + 0x9C0);
        }

        // 0xE1BFB: 1 = dieses Mal kein voller Neuaufbau des Wegnetzes
        private static int Bremsen()
        {
            if (_letzter != int.MinValue && _takt >= _letzter && _takt - _letzter < _abstand.Value) { Gebremst++; return 1; }
            _letzter = _takt; Neuaufbauten++;
            L("full recalculation of the path network (throttled so far: " + Gebremst + ")");
            return 0;
        }

        // 0x196379 in 0x196280, nur Assassinen (Typ 73): Laufziel (x, y) wird gesetzt, 0x60AD6E8 = diese Suche darf klettern
        private static void Ziel(int i, int x, int y)
        {
            try
            {
                int uid = *(int*)(Einheit(i) + 0x6F0);
                int* klettern = (int*)(_b + KLETTER);
                if (*klettern != 0) { _auftrag[i] = new Auftrag { Uid = uid, X = x, Y = y }; Gemerkt++; return; }
                if (!_auftrag.TryGetValue(i, out Auftrag a) || a.Uid != uid || a.X != x || a.Y != y) return;
                *klettern = 1; Geklettert++;
                L($"assassin {i} continues his way to {x},{y} by climbing");
            }
            catch (Exception ex) { Fehler(ex); }
        }

        // 0x185EC9 in 0x1855A0: Schritt gesperrt, Ziel (+0x720/+0x722) liegt in einem unerreichbaren Gebiet; 1 = trotzdem neu suchen (klettern)
        private static int Weiter(int i)
        {
            byte* e = Einheit(i);
            return _auftrag.TryGetValue(i, out Auftrag a) && a.Uid == *(int*)(e + 0x6F0) && a.X == *(short*)(e + 0x720) && a.Y == *(short*)(e + 0x722) ? 1 : 0;
        }

        private static int Schritte(int x, int y) => *(short*)(_b + 0x5225B10 + (long)(*(int*)(_b + 0x402FF2C + y * 12) + x) * 2);

        // 0xF4ACF anstelle von 0xDA590: Ziel im selben Gebiet, die Suche darf klettern. 0 = Vanilla sucht danach die Kletterroute
        private static int Wegwahl(IntPtr pf, int xa, int ya, int xz, int yz, int grenze, int null7)
        {
            int r = _zuFuss(pf, xa, ya, xz, yz, grenze, null7);
            try
            {
                if (r == 0 && grenze < 400000) r = _zuFuss(pf, xa, ya, xz, yz, 400000, null7);
                if (r == 0) return 0;
                int fuss = Schritte(xz, yz);
                if (fuss < _ab.Value) return r;
                if (_klettern(pf, xa, ya, xz, yz, 400000, null7) != 0 && Schritte(xz, yz) * 100 <= fuss * (100 - _ersparnis.Value)) { Kurz++; L($"assassin climbs: {Schritte(xz, yz)} steps instead of {fuss}"); return 1; }
                Lang++;
                return _zuFuss(pf, xa, ya, xz, yz, 400000, null7);
            }
            catch (Exception ex) { Fehler(ex); return r; }
        }
    }
}
