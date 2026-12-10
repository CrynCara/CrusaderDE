// Pure bazaar arithmetic without game dependencies (from BienenstockDE, design 2026-12-05-schafkette-design.md).
using System;

namespace xCara.Core
{
    public static class BazaarLogic
    {
        /// <summary>Abdeckung in Prozent: versorgte Bürger (Basare mit Vorrat × Bürger je Basar) / Bevölkerung, höchstens 100.</summary>
        public static int Coverage(int bazaarsWithStock, int perBazaar, int population)
        {
            if (bazaarsWithStock <= 0 || perBazaar <= 0 || population <= 0) return 0;
            long served = (long)bazaarsWithStock * perBazaar;
            return (int)Math.Min(100L, served * 100L / population);
        }

        /// <summary>Bonus in ganzen Punkten: Abdeckungsanteil von maxCoverage (kaufmännisch gerundet) + Sorten × perSort,
        /// nur wenn Abdeckung > 0.</summary>
        public static int BonusPoints(int coverage, int sorts, int maxCoverage, int perSort)
        {
            if (coverage <= 0) return 0;
            int c = Math.Min(100, coverage);
            return (c * Math.Max(0, maxCoverage) + 50) / 100 + Math.Max(0, sorts) * Math.Max(0, perSort);
        }

        /// <summary>Nachschub: so viele Stück, wie bis zum Höchstvorrat fehlen, aber nur aus dem Teil des Lagers über der Reserve.</summary>
        public static int Refill(int stock, int max, int playerStock, int reserve)
        {
            int need = Math.Max(0, max - Math.Max(0, stock));
            int spare = Math.Max(0, playerStock - Math.Max(0, reserve));
            return Math.Min(need, spare);
        }
    }
}
