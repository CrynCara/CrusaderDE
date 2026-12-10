// Reine Imker-Logik ohne APIShared/Spiel-Abhängigkeiten (auch vom Stub-Test eingebunden):
// Ring lesen, Spielstand-Format der offenen Ankünfte, Ausweich-Reihenfolge beim Einbuchen.
using System;
using System.Collections.Generic;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe class ImkerLogic
    {
        internal struct Arrival { public int Hive, Granary, Player, Unit, Amount, Kind; public uint HiveGid, GranaryGid; }

        // ---- Ring (Layout ImkerStubs). Nur der Simulationsthread schreibt.

        internal static Arrival ReadEntry(byte* ring, int counter)
        {
            byte* e = ring + ImkerStubs.Entries + (counter & (ImkerStubs.Capacity - 1)) * ImkerStubs.EntrySize;
            return new Arrival
            {
                Hive = *(int*)(e + ImkerStubs.EHive), HiveGid = *(uint*)(e + ImkerStubs.EHiveGid),
                Granary = *(int*)(e + ImkerStubs.EGranary), GranaryGid = *(uint*)(e + ImkerStubs.EGranaryGid),
                Player = *(int*)(e + ImkerStubs.EPlayer), Unit = *(int*)(e + ImkerStubs.EUnit),
                Amount = *(int*)(e + ImkerStubs.EAmount), Kind = *(int*)(e + ImkerStubs.EKind),
            };
        }

        /// <summary>Nächste offene Ankunft entnehmen. False = Ring leer (oder Zähler unplausibel → Ring geleert).</summary>
        internal static bool TryDequeue(byte* ring, out Arrival a)
        {
            a = default;
            if (ring == null) return false;
            int write = *(int*)(ring + ImkerStubs.Write), read = *(int*)(ring + ImkerStubs.Read);
            int pending = write - read;
            if (pending <= 0) return false;
            if (pending > ImkerStubs.Capacity) { *(int*)(ring + ImkerStubs.Read) = write; return false; }
            a = ReadEntry(ring, read);
            *(int*)(ring + ImkerStubs.Read) = read + 1;
            return true;
        }

        /// <summary>Offene Einträge ohne Entnahme (Speicher-Thread zwischen zwei Schritten).</summary>
        internal static List<Arrival> Peek(byte* ring)
        {
            var list = new List<Arrival>();
            if (ring == null) return list;
            int write = *(int*)(ring + ImkerStubs.Write), read = *(int*)(ring + ImkerStubs.Read);
            int n = Math.Max(0, Math.Min(ImkerStubs.Capacity, write - read));
            for (int i = 0; i < n; i++) list.Add(ReadEntry(ring, read + i));
            return list;
        }

        // ---- Spielstand-Eintrag "pending": Anzahl (Int32 LE), dann je Ankunft 8 × Int32
        // (Bienenstock, -GlobalId, Kornspeicher, -GlobalId, Spieler, Einheit, Menge, Art).

        internal const int MaxSavedEntries = 4096;

        internal static byte[] Encode(IList<Arrival> list)
        {
            var bytes = new byte[4 + list.Count * 32];
            Put(bytes, 0, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                Arrival a = list[i];
                int at = 4 + i * 32;
                Put(bytes, at, a.Hive); Put(bytes, at + 4, (int)a.HiveGid); Put(bytes, at + 8, a.Granary); Put(bytes, at + 12, (int)a.GranaryGid);
                Put(bytes, at + 16, a.Player); Put(bytes, at + 20, a.Unit); Put(bytes, at + 24, a.Amount); Put(bytes, at + 28, a.Kind);
            }
            return bytes;
        }

        /// <summary>Null bei ungültigem Format.</summary>
        internal static Arrival[] Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4) return null;
            int n = Get(bytes, 0);
            if (n < 0 || n > MaxSavedEntries || bytes.Length != 4 + n * 32) return null;
            var entries = new Arrival[n];
            for (int i = 0; i < n; i++)
            {
                int at = 4 + i * 32;
                entries[i] = new Arrival
                {
                    Hive = Get(bytes, at), HiveGid = (uint)Get(bytes, at + 4), Granary = Get(bytes, at + 8), GranaryGid = (uint)Get(bytes, at + 12),
                    Player = Get(bytes, at + 16), Unit = Get(bytes, at + 20), Amount = Math.Max(0, Math.Min(100, Get(bytes, at + 24))), Kind = Get(bytes, at + 28),
                };
            }
            return entries;
        }

        private static void Put(byte[] b, int at, int v) { for (int i = 0; i < 4; i++) b[at + i] = (byte)(v >> (8 * i)); }
        private static int Get(byte[] b, int at) => b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24;

        // ---- Einbuchen

        internal struct Booking { public int Booked, Excess, Reserved, Applied, Returned, Lost; }

        /// <summary>Gebucht wird genau, was der Arbeiter abliefert (0.5.3: Furcht-Faktor und Produktionsbonus wirken wie bei
        /// jedem nativen Gut). <paramref name="inFlight"/> (−1 = Bienenstock weg) ist die Reservierung aus dem Puffer:
        /// davon wird Reserved = min(Menge, Reservierung) abgebucht; der Rest der Menge ist durch den Bonus neu entstandener
        /// Honig (Excess, nur Info). Danach die Reihenfolge Ziel-Kornspeicher → andere Kornspeicher → zurück in den Puffer → verloren. Jede Stufe
        /// bekommt die Restmenge und liefert, was sie angenommen hat (0..Rest).</summary>
        internal static Booking Book(int amount, int inFlight, Func<int, int> target, Func<int, int> others, Func<int, int> backToHive)
        {
            var r = new Booking();
            if (amount <= 0) return r;
            r.Booked = amount;
            r.Reserved = inFlight < 0 ? 0 : Math.Min(amount, inFlight);
            r.Excess = inFlight < 0 ? 0 : amount - r.Reserved;
            int rest = r.Booked;
            rest -= Clamp(target?.Invoke(rest) ?? 0, rest);
            if (rest > 0) rest -= Clamp(others?.Invoke(rest) ?? 0, rest);
            r.Applied = r.Booked - rest;
            if (rest > 0) { r.Returned = Clamp(backToHive?.Invoke(rest) ?? 0, rest); rest -= r.Returned; }
            r.Lost = rest;
            return r;
        }

        private static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;
    }
}
