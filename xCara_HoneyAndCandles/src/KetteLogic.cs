// Reine Logik der Kerzenkette (0.8.0) ohne APIShared/Spiel-Abhängigkeiten (auch vom Stub-Test eingebunden):
// Ladungsmengen (Umrechnung der getragenen Stücke), Ladungsfolge des Imkers, Feldklassifizierung für die Stubs,
// Ereignis-Ring und Spielstand-Format der offenen Brauer-Ereignisse.
//
// Mengen: der Imker (Milchbauer) trägt je Ladung die native Ausbeute 0x18D940(unit, 3, 1) – 3 Stück in der Kampagne,
// im Gefecht/Mehrspieler im Mittel 4,5 (+50 %, Modus 0x8574B90 ≠ 0), dazu Furcht-Faktor/Produktionsbonus. Gebucht wird je
// Stück Basis/3 Einheiten mit Rest je Bienenstock und Art: so ergibt eine Kampagnen-Ladung genau die eingestellte Basis
// (Honig 7, Wachs 2) und das Gefecht genau das 1,5-Fache – dieselbe Regel wie bei Käse und Eisen.
using System;
using System.Collections.Generic;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe class KetteLogic
    {
        /// <summary>Native Basis der Imker-Ausbeute (0x18D940(unit, 3, 1) bei 0x13727E).</summary>
        internal const int NativeBase = 3;

        /// <summary>Einheiten für <paramref name="pieces"/> abgelieferte Stücke bei <paramref name="baseUnits"/> je
        /// Kampagnen-Ladung; <paramref name="remainder"/> (0..2) trägt den Bruchteil zur nächsten Ankunft.</summary>
        internal static int Scale(int pieces, int baseUnits, ref int remainder)
        {
            if (pieces <= 0 || baseUnits <= 0) return 0;
            if (remainder < 0 || remainder >= NativeBase) remainder = 0;
            long total = (long)pieces * baseUnits + remainder;
            remainder = (int)(total % NativeBase);
            return (int)Math.Min(int.MaxValue, total / NativeBase);
        }

        /// <summary>Höchstens so viele Einheiten bringt ein Stück (Platzbedarf je Stück in den Stubs).</summary>
        internal static int NeedPerPiece(int baseUnits) => Math.Max(1, (baseUnits + NativeBase - 1) / NativeBase);

        /// <summary>Skip = Wachs nicht erlaubt (KI, Kette aus); SkipNoTarget = für die fällige Art gibt es kein Ziel (Honig: kein
        /// Kornspeicher des Besitzers mit Platz; Wachs: kein Lagerfeld für Wachs). 0.8.1: sonst hielte der Imker die Ladung fest,
        /// käme nie heim, und die andere Art bliebe für immer aus (Abnahme Lauf 1: ohne Kornspeicher nie Wachs).</summary>
        internal enum HiveAction { None, Arm, Skip, SkipNoTarget }

        /// <summary>Ladungsfolge eines Bienenstocks je Produktionssekunde (Simulation, deterministisch).
        /// Fortschritt nur mit Imker; die nächste Art braucht <c>Dauer(Art)</c> Sekunden. Ist sie erreicht:
        /// Wachs ohne Wachs-Erlaubnis (KI, Kette aus) → Zeitfenster verstreicht ohne Ladung (Skip, die Honigrate bleibt);
        /// sonst Ladung bereitstellen, wenn der Imker zu Hause wartet (Arm), sonst bei der Dauer warten (wie der native
        /// Käse-Zähler, der ohne Abholung nicht weiterläuft). Byte-Werte: Fortschritt höchstens 255.</summary>
        internal static HiveAction HiveStep(ref int progress, ref int nextKind, int seconds, bool staffed, bool canArm,
            bool waxAllowed, int honeySeconds, int waxSeconds, out int armedKind, bool honeyTarget = true, bool waxTarget = true)
        {
            armedKind = -1;
            if (nextKind != 0 && nextKind != 1) nextKind = 0;
            if (progress < 0) progress = 0;
            if (staffed && seconds > 0) progress = (int)Math.Min(255L, (long)progress + seconds);
            int duration = nextKind == 1 ? waxSeconds : honeySeconds;
            if (progress < duration) return HiveAction.None;
            if (nextKind == 1 && !waxAllowed)
            {
                progress -= duration;
                nextKind = 0;
                return HiveAction.Skip;
            }
            if (!(nextKind == 1 ? waxTarget : honeyTarget))
            {
                // Kein Ziel für diese Art: Fenster verstreicht ohne Ladung, die andere Art ist als Nächstes dran.
                progress -= duration;
                nextKind = 1 - nextKind;
                return HiveAction.SkipNoTarget;
            }
            if (!canArm)
            {
                progress = duration;
                return HiveAction.None;
            }
            progress -= duration;
            armedKind = nextKind;
            nextKind = 1 - nextKind;
            return HiveAction.Arm;
        }

        /// <summary>Feld-Klassifizierung für die Stubs.</summary>
        internal struct SectorInfo { public int Claim, RoomWax, RoomCandle, AvailWax; }

        /// <summary>state: 1 frei (native leer), 3 belegt (eigene Ware: waxQty/candleQty ≥ 0), sonst blockiert.</summary>
        internal static SectorInfo Classify(int state, bool claimedByWax, bool claimedByCandle, int quantity, int capacity,
            int waxStack, int candleStack)
        {
            var s = new SectorInfo { Claim = KetteStubs.ClaimBlocked };
            if (state == 1)
            {
                s.Claim = KetteStubs.ClaimNone;
                s.RoomWax = Math.Max(0, waxStack);
                s.RoomCandle = Math.Max(0, candleStack);
            }
            else if (state == 3 && claimedByWax)
            {
                s.Claim = KetteStubs.ClaimWax;
                s.RoomWax = Math.Max(0, capacity - quantity);
                s.AvailWax = Math.Max(0, quantity);
            }
            else if (state == 3 && claimedByCandle)
            {
                s.Claim = KetteStubs.ClaimCandle;
                s.RoomCandle = Math.Max(0, capacity - quantity);
            }
            return s;
        }

        // ---- Ereignis-Ring (Layout KetteStubs). Nur der Simulationsthread schreibt.

        internal struct Event { public int Type, Building, Sector, Player, Unit, Amount; public uint BuildingGid, SectorGid; }

        internal static Event ReadEvent(byte* data, int counter)
        {
            byte* e = data + KetteStubs.RingOffset + (counter & (KetteStubs.Capacity - 1)) * KetteStubs.EntrySize;
            return new Event
            {
                Type = *(int*)(e + KetteStubs.EType), Building = *(int*)(e + KetteStubs.EBuilding), BuildingGid = *(uint*)(e + KetteStubs.EBuildingGid),
                Sector = *(int*)(e + KetteStubs.ESector), SectorGid = *(uint*)(e + KetteStubs.ESectorGid), Player = *(int*)(e + KetteStubs.EPlayer),
                Unit = *(int*)(e + KetteStubs.EUnit), Amount = *(int*)(e + KetteStubs.EAmount),
            };
        }

        internal static bool TryDequeue(byte* data, out Event e)
        {
            e = default;
            if (data == null) return false;
            int write = *(int*)(data + KetteStubs.Write), read = *(int*)(data + KetteStubs.Read);
            int pending = write - read;
            if (pending <= 0) return false;
            if (pending > KetteStubs.Capacity) { *(int*)(data + KetteStubs.Read) = write; return false; }
            e = ReadEvent(data, read);
            *(int*)(data + KetteStubs.Read) = read + 1;
            return true;
        }

        internal static List<Event> Peek(byte* data)
        {
            var list = new List<Event>();
            if (data == null) return list;
            int write = *(int*)(data + KetteStubs.Write), read = *(int*)(data + KetteStubs.Read);
            int n = Math.Max(0, Math.Min(KetteStubs.Capacity, write - read));
            for (int i = 0; i < n; i++) list.Add(ReadEvent(data, read + i));
            return list;
        }

        // ---- Spielstand "pending": Anzahl (Int32 LE), dann je Ereignis 8 × Int32
        // (Art, Kerzenzieher, -GlobalId, Feld, -GlobalId, Spieler, Einheit, Menge).

        internal const int MaxSavedEvents = 4096;

        internal static byte[] Encode(IList<Event> list)
        {
            var bytes = new byte[4 + list.Count * 32];
            Put(bytes, 0, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                Event e = list[i];
                int at = 4 + i * 32;
                Put(bytes, at, e.Type); Put(bytes, at + 4, e.Building); Put(bytes, at + 8, (int)e.BuildingGid); Put(bytes, at + 12, e.Sector);
                Put(bytes, at + 16, (int)e.SectorGid); Put(bytes, at + 20, e.Player); Put(bytes, at + 24, e.Unit); Put(bytes, at + 28, e.Amount);
            }
            return bytes;
        }

        internal static Event[] Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4) return null;
            int n = Get(bytes, 0);
            if (n < 0 || n > MaxSavedEvents || bytes.Length != 4 + n * 32) return null;
            var events = new Event[n];
            for (int i = 0; i < n; i++)
            {
                int at = 4 + i * 32;
                events[i] = new Event
                {
                    Type = Get(bytes, at), Building = Get(bytes, at + 4), BuildingGid = (uint)Get(bytes, at + 8), Sector = Get(bytes, at + 12),
                    SectorGid = (uint)Get(bytes, at + 16), Player = Get(bytes, at + 20), Unit = Get(bytes, at + 24),
                    Amount = Math.Max(0, Math.Min(100, Get(bytes, at + 28))),
                };
            }
            return events;
        }

        // ---- Holgänge der Priester (Stufe B, 0.9.0). Spielstand "priests": Anzahl, dann je Holgang 9 × Int32
        // (Einheit, -GlobalId, Kirche, -GlobalId, Feld, -GlobalId, Spieler, Phase, getragene Kerzen).

        internal struct Fetch { public int Unit, Church, Sector, Player, Phase, Carried; public uint UnitGid, ChurchGid, SectorGid; }

        internal const int MaxSavedFetches = 512, FetchRecord = 36;

        internal static byte[] EncodeFetches(Fetch[] list)
        {
            int n = list == null ? 0 : Math.Min(list.Length, MaxSavedFetches);
            var bytes = new byte[4 + n * FetchRecord];
            Put(bytes, 0, n);
            for (int i = 0; i < n; i++)
            {
                Fetch f = list[i];
                int at = 4 + i * FetchRecord;
                Put(bytes, at, f.Unit); Put(bytes, at + 4, (int)f.UnitGid); Put(bytes, at + 8, f.Church); Put(bytes, at + 12, (int)f.ChurchGid);
                Put(bytes, at + 16, f.Sector); Put(bytes, at + 20, (int)f.SectorGid); Put(bytes, at + 24, f.Player); Put(bytes, at + 28, f.Phase);
                Put(bytes, at + 32, f.Carried);
            }
            return bytes;
        }

        internal static Fetch[] DecodeFetches(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4) return null;
            int n = Get(bytes, 0);
            if (n < 0 || n > MaxSavedFetches || bytes.Length != 4 + n * FetchRecord) return null;
            var list = new Fetch[n];
            for (int i = 0; i < n; i++)
            {
                int at = 4 + i * FetchRecord;
                list[i] = new Fetch
                {
                    Unit = Get(bytes, at), UnitGid = (uint)Get(bytes, at + 4), Church = Get(bytes, at + 8), ChurchGid = (uint)Get(bytes, at + 12),
                    Sector = Get(bytes, at + 16), SectorGid = (uint)Get(bytes, at + 20), Player = Get(bytes, at + 24),
                    Phase = Get(bytes, at + 28), Carried = Math.Max(0, Math.Min(250, Get(bytes, at + 32))),
                };
            }
            return list;
        }

        /// <summary>Kerzen für einen Holgang: so viele, wie bis zum Höchstvorrat fehlen, höchstens der Bestand im Feld.</summary>
        internal static int FetchAmount(int stock, int capacity, int available) =>
            Math.Max(0, Math.Min(capacity - Math.Max(0, stock), available));

        /// <summary>Holgang nötig: Vorrat unter <paramref name="percent"/> % des Höchstvorrats.</summary>
        internal static bool NeedsCandles(int stock, int capacity, int percent) =>
            capacity > 0 && stock >= 0 && (long)stock * 100 < (long)capacity * percent;

        /// <summary>Zustand des Priesters "wieder in der Kirche": Zustand 2 oder Einblenden 0x6D mit Folgezustand 2.</summary>
        internal static bool BackInChurch(int state, int next) =>
            state == KetteStubs.PriestStateInside || (state == KetteStubs.PriestStateFade && next == KetteStubs.PriestStateInside);

        private static void Put(byte[] b, int at, int v) { for (int i = 0; i < 4; i++) b[at + i] = (byte)(v >> (8 * i)); }
        private static int Get(byte[] b, int at) => b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24;

        // ---- Raten (nur Anzeige/Log): Einheiten je Spielminute bei Basis je Ladung und Zyklus (Sekunden)

        internal static double PerMinute(int unitsPerCycle, int cycleSeconds) =>
            cycleSeconds <= 0 ? 0 : unitsPerCycle * 60.0 / cycleSeconds;

        /// <summary>Platz in Stück-Einheiten reservieren: Stub-Reservierung (Bedarf je Stück).</summary>
        internal static int CandlesPerPiece(int factor) => Math.Max(1, factor);
    }
}
