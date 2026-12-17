// UcpDE 0.12.0 – UCP3-Idee „Stable Rework“ (Funktion o_stable_rework).
//
// DE wie HD 1.41: Ein Stall (Gebäudetyp 35) hat höchstens 4 Pferde. Byte +0x2F3 = Pferde des Stalls (der Stallknecht
// bringt sie, 0x158898/0x158FCB: inc +0x2F3), Byte +0x303 = davon an Ritter vergeben. Platzliste der Ritter: +0x33C
// (4 × Einheiten-Id, short) und +0x344 (4 × Einheiten-Uid, int). Rekrutieren 0x190CA0 → 0xD4040 sucht einen Stall mit
// +0x2F3 > +0x303, trägt den Ritter in einen freien Platz ein, +0x303 += 1; der Ritter merkt sich Stall (+0xA2E) und
// Stall-Uid (+0xA38). Erst wenn der Ritter stirbt (0x16F47B…0x16F4B1), sinken +0x2F3 und +0x303 – dann darf der Knecht
// nachliefern. Folge: Ein Stall versorgt höchstens 4 lebende Ritter.
//
// Rework: Ein Ritter gibt seinen Platz FreigabeSekunden nach dem Rekrutieren zurück (genau die Buchung des Todesfalls,
// danach +0xA2E = 0, damit sein späterer Tod nichts mehr abzieht). Der Knecht füllt dann wieder auf – die Wartezeit ist
// die Bremse („reduce the base horse spawn rate“). Kein Eingriff in Spielcode, nur C# im Simulationstakt.
using System;
using BepInEx.Configuration;

namespace UcpDE
{
    internal static unsafe class Stallpferde
    {
        private const long UNITS = 0x67E8400, UNIT_SLOTS = 0x3668E34, BUILDINGS = 0x64CCBB0;
        private const int US = 0x490, BS = 0x32C, U_STATE = 0x6E4, U_TYPE = 0x6E6, U_UID = 0x6F0, U_STALL = 0xA2E, U_STALLUID = 0xA38;
        private const int B_STATE = 0x12C, B_TYPE = 0x12E, B_UID = 0x134, B_PFERDE = 0x2F3, B_VERGEBEN = 0x303, B_PLATZ = 0x33C, B_PLATZUID = 0x344;
        private const int KNIGHT = 28, STABLES = 35, TPS = 40;
        private static byte* _b;
        private static int _slots, _logs;
        private static ConfigEntry<int> _sekunden;
        private static ConfigEntry<bool> _log;
        private static int[] _seit = new int[0];   // je Einheit: Takt, ab dem der Ritter mit Stallplatz gesehen wurde (+1)
        private static int _letzterTakt;
        internal static int Freigegeben;

        internal static void Starten(IntPtr basis, ConfigFile cfg)
        {
            _b = (byte*)basis;
            _slots = *(int*)(_b + UNIT_SLOTS);
            if (_slots <= 0 || _slots > 100000) _slots = 10000;
            _seit = new int[_slots + 1];
            _sekunden = cfg.Bind("Stable", "ReleaseSeconds", 90, new ConfigDescription("o_stable_rework: this many game seconds after recruiting, a knight returns his stable slot; then the stable boy delivers a new horse. 0 = immediately.", new AcceptableValueRange<int>(0, 3600)));
            _log = cfg.Bind("Stable", "Log", true, "o_stable_rework: write releases to the log (max 100 lines).");
            SimTakt.Anmelden("stable-rework", Takt, "o_stable_rework");
        }

        private static void Takt(int tick)
        {
            try
            {
                if (tick < 0) return;
                if (tick < _letzterTakt) Array.Clear(_seit, 0, _seit.Length);   // neue Mission
                _letzterTakt = tick;
                if (tick % 20 != 7) return;   // zweimal je Sekunde reicht
                int warte = _sekunden.Value * TPS;
                byte* units = _b + UNITS;
                int n = *(int*)units;
                if (n > _slots) n = _slots;
                for (int i = 1; i < n; i++)
                {
                    byte* u = units + (long)i * US;
                    short stall = *(short*)(u + U_STALL);
                    if (stall <= 0 || *(short*)(u + U_STATE) != 2 || *(short*)(u + U_TYPE) != KNIGHT) { _seit[i] = 0; continue; }
                    if (_seit[i] == 0) { _seit[i] = tick + 1; continue; }
                    if (tick + 1 - _seit[i] < warte) continue;
                    _seit[i] = 0;
                    Freigeben(i, u, stall);
                }
            }
            catch (Exception e) { if (_logs++ < 5) Plugin.Log.LogError("[o_stable_rework] " + e); }
        }

        // Buchung wie beim Tod des Ritters (0x16F47B…), dazu Platz in der Ritterliste leeren und Verweis am Ritter löschen.
        private static void Freigeben(int id, byte* u, short stall)
        {
            *(short*)(u + U_STALL) = 0;
            byte* g = _b + BUILDINGS + (long)stall * BS;
            if (*(int*)(g + B_UID) != *(int*)(u + U_STALLUID) || *(short*)(g + B_TYPE) != STABLES || *(short*)(g + B_STATE) == 0) return;
            sbyte pferde = *(sbyte*)(g + B_PFERDE), vergeben = *(sbyte*)(g + B_VERGEBEN);
            if (pferde <= 0) return;
            *(sbyte*)(g + B_PFERDE) = (sbyte)(pferde - 1);
            *(sbyte*)(g + B_VERGEBEN) = (sbyte)(vergeben - 1);
            for (int k = 0; k < 4; k++)
                if (*(short*)(g + B_PLATZ + k * 2) == id) { *(short*)(g + B_PLATZ + k * 2) = 0; *(int*)(g + B_PLATZUID + k * 4) = 0; }
            Freigegeben++;
            if (_log.Value && _logs < 100) { _logs++; Plugin.Log.LogInfo($"[o_stable_rework] knight {id} releases a slot in stable {stall} (horses {pferde}->{pferde - 1}, assigned {vergeben}->{vergeben - 1})"); }
        }
    }
}
