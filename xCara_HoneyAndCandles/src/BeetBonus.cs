// Beet-Bonus (0.15.0), Entscheidung xCara 04.12.2026: Blumenbeete (gute Dinge) im Radius des Bienenstocks erhöhen seine
// Ausbeute, je Beet +ProzentJeBeet, höchstens +MaxProzent. Recherche <doc> §1, §3.
//
// - Beet = Gebäudetyp 66 STRUCT_GARDEN (alle zwölf Garten-Mapper 160–171, 2×2/3×3/4×4), nur des Besitzers des Bienenstocks.
//   Jedes Beet zählt 1, gleich welche Größe. Maibaum, Statue, Schrein, Bär, Teich zählen nicht (keine Blumen).
// - Abstand: Chebyshev zwischen den Grundflächen (Bienenstock Kachelgroesse×Kachelgroesse, Beet r_OccupyTileGridSize) ≤ Radius.
// - Wirkung auf die MENGE je Ankunft (Honig und Wachs, Imker-Modus): Einheiten × (100 + Bonus) / 100. Der Bruchteil (Hundertstel)
//   wird je Bienenstock und Art in einem verwalteten Zähler weitergetragen (nicht gespeichert: nach dem Laden auf allen Rechnern
//   gleich 0, höchstens 1 Einheit je Bienenstock geht verloren). Ein Faktor auf die Zeit verpufft, weil die Tour des Imkers die Rate
//   begrenzt (Recherche §3.2).
// - Bonus wird bei der Ankunft aus dem letzten Scan berechnet (Bienenstock weg → kein Bonus). Deterministisch: Ganzzahlen,
//   aufsteigende IDs, Einstellungen in der Einigungs-ID honey-production-v5.
// - Zeitgeber-Modus (Honig.Arbeiter = false) bleibt ohne Bonus.
using System;
using System.Collections.Generic;
using System.Threading;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static unsafe partial class Honig
    {
        internal static bool BedBonusOn = true;
        internal static int BedRadius = 8, BedPercent = 10, BedMaxPercent = 50, HiveSize = 3;

        private struct Bed { public int Id, Owner, X, Y, Size; }
        private static readonly List<Bed> Beds = new List<Bed>();
        private static readonly Dictionary<long, int> BonusRemainder = new Dictionary<long, int>();

        // Diagnose
        internal static long BonusUnits, BonusArrivals;
        internal static string BonusState = "";

        internal static string BedBonusId => BedBonusOn ? $"-bb{BedRadius}.{BedPercent}.{BedMaxPercent}" : "-bb0";

        // Aus Scan(): Beete sammeln.
        private static void ScanBed(GameBuilding* b, int index, int owner)
        {
            if (!BedBonusOn || b->r_BuildingType != eStructs.STRUCT_GARDEN) return;
            Beds.Add(new Bed { Id = index + 1, Owner = owner, X = b->r_TilePositionXBegin, Y = b->r_TilePositionYBegin,
                               Size = Math.Max(1, (int)b->r_OccupyTileGridSize) });
        }

        /// <summary>Anzahl eigener Beete im Radius um die Grundfläche mit Ecke (x, y).</summary>
        internal static int BedsNear(int owner, int x, int y, int size)
        {
            int n = 0;
            foreach (Bed g in Beds)
            {
                if (g.Owner != owner) continue;
                int dx = Math.Max(0, Math.Max(g.X - (x + size - 1), x - (g.X + g.Size - 1)));
                int dy = Math.Max(0, Math.Max(g.Y - (y + size - 1), y - (g.Y + g.Size - 1)));
                if (Math.Max(dx, dy) <= BedRadius) n++;
            }
            return n;
        }

        internal static int BonusPercentFor(int beds) => Math.Min(BedMaxPercent, Math.Max(0, beds) * BedPercent);

        /// <summary>Bonus in Prozent für den lebenden Bienenstock (Id, GlobalId), sonst 0.</summary>
        private static int BonusFor(int hive, uint gid)
        {
            if (!BedBonusOn) return 0;
            foreach (Hive h in Hives)
                if (h.Id == hive && h.GlobalId == gid) return BonusPercentFor(BedsNear(h.Owner, h.X, h.Y, HiveSize));
            return 0;
        }

        /// <summary>Einheiten mit Bonus; kind 0 Honig, 1 Wachs (getrennte Bruchteile).</summary>
        private static int WithBonus(int units, int hive, uint gid, int kind)
        {
            if (units <= 0) return units;
            int bonus = BonusFor(hive, gid);
            if (bonus <= 0) return units;
            long key = ((long)gid << 8) | (uint)(kind & 1);
            BonusRemainder.TryGetValue(key, out int rem);
            long total = (long)units * bonus + rem;
            int extra = (int)(total / 100);
            BonusRemainder[key] = (int)(total % 100);
            BonusArrivals++;
            BonusUnits += extra;
            return units + extra;
        }

        private static void ResetBedBonus() { BonusRemainder.Clear(); Volatile.Write(ref _hiveOrigins, null); }

        // ---- Für den Blumen-Boden (Unity liest ohne Sperre): Ecken der fertigen Bienenstöcke, x | y << 16.
        private static int[] _hiveOrigins;
        internal static int[] HiveOrigins => Volatile.Read(ref _hiveOrigins);

        private static void PublishHiveOrigins()
        {
            int[] old = Volatile.Read(ref _hiveOrigins);
            bool same = old != null && old.Length == Hives.Count;
            for (int i = 0; same && i < Hives.Count; i++) same = old[i] == ((Hives[i].X & 0xFFFF) | (Hives[i].Y << 16));
            if (same) return;
            var o = new int[Hives.Count];
            for (int i = 0; i < o.Length; i++) o[i] = (Hives[i].X & 0xFFFF) | (Hives[i].Y << 16);
            Volatile.Write(ref _hiveOrigins, o);
        }

        /// <summary>Kurzfassung je Bienenstock für Log/Diagnose (Simulationsthread).</summary>
        private static void PublishBonusState()
        {
            if (!BedBonusOn) { BonusState = ""; return; }
            var parts = new List<string>();
            foreach (Hive h in Hives)
            {
                int beds = BedsNear(h.Owner, h.X, h.Y, HiveSize);
                if (beds > 0) parts.Add($"{h.Id}(P{h.Owner}):{beds}→+{BonusPercentFor(beds)}%");
            }
            BonusState = string.Join(" ", parts);
        }
    }
}
