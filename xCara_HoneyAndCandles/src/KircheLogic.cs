// Reine Rechenlogik für "Kerzen in Kirchengebäuden" (0.7.0, Stufe A): Größenstufe, Segensdauer, Verbrauch, Abdeckungs-
// zuschlag. Nur Ganzzahlen, keine Spiel- oder APIShared-Abhängigkeit; wird zusätzlich vom Stub-Test eingebunden.
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KircheLogic
    {
        /// <summary>Native Gebäudetypen (eStructs STRUCT_CHURCH1..3): Kapelle 36, Kirche 37, Kathedrale 38.</summary>
        internal const int ChapelType = 36, ChurchType = 37, CathedralType = 38;
        internal const int Sizes = 3;
        internal static readonly string[] SizeNames = { "Kapelle", "Kirche", "Kathedrale" };

        /// <summary>Größenstufe 0 Kapelle, 1 Kirche, 2 Kathedrale; −1 für jeden anderen Typ.</summary>
        internal static int SizeOf(int buildingType) =>
            buildingType >= ChapelType && buildingType <= CathedralType ? buildingType - ChapelType : -1;

        /// <summary>Einstellungen je Größenstufe (Index 0..2). Alle Werte gehen in die Einigungs-ID.</summary>
        internal sealed class Settings
        {
            /// <summary>Segensdauer in Prozent der Vanilla-Dauer 8000 Ticks (100..400).</summary>
            public int[] DurationPercent = { 125, 150, 200 };
            /// <summary>Höchster Abdeckungszuschlag in Prozentpunkten, wenn alle Gebäude dieser Größe Kerzen haben (0..50).</summary>
            public int[] BonusPoints = { 10, 15, 20 };   // 0.7.3 (Entscheidung xCara; vorher 5/10/15)
            /// <summary>Spielsekunden je verbrannter Kerze, solange der Priester anwesend ist (10..250).</summary>
            public int[] BurnSeconds = { 120, 90, 60 };
            /// <summary>Höchstvorrat je Gebäude (1..250).</summary>
            public int[] Capacity = { 20, 30, 40 };

            internal string Describe() =>
                $"d{DurationPercent[0]}.{DurationPercent[1]}.{DurationPercent[2]}-b{BonusPoints[0]}.{BonusPoints[1]}.{BonusPoints[2]}" +
                $"-s{BurnSeconds[0]}.{BurnSeconds[1]}.{BurnSeconds[2]}-c{Capacity[0]}.{Capacity[1]}.{Capacity[2]}";

            /// <summary>Werte in die erlaubten Bereiche ziehen (Konfiguration ist schon begrenzt; doppelte Sicherung).</summary>
            internal void Clamp()
            {
                for (int i = 0; i < Sizes; i++)
                {
                    DurationPercent[i] = KircheLogic.Clamp(DurationPercent[i], 100, 400);
                    BonusPoints[i] = KircheLogic.Clamp(BonusPoints[i], 0, 50);
                    BurnSeconds[i] = KircheLogic.Clamp(BurnSeconds[i], 10, 250);
                    Capacity[i] = KircheLogic.Clamp(Capacity[i], 1, 250);
                }
            }
        }

        internal static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>Segensdauer in Ticks: 8000 · Prozent / 100 (ganzzahlig, 8000..32000).</summary>
        internal static int DurationTicks(int percent) => KircheStubs.VanillaDuration * Clamp(percent, 100, 400) / 100;

        /// <summary>Native Kartenticks je Spielsekunde (wie Honig/Kerzenzieher).</summary>
        internal const int TicksPerSecond = 40;

        /// <summary>Spielsekunden-Grenzen (Vielfache von 40 des Kartenzählers) im Intervall (lastTick, lastTick + elapsed]:
        /// die Zeitbasis des Verbrauchs. Unabhängig davon, in welchen Abständen der Tick-Callback kommt.</summary>
        internal static long SecondBoundaries(int lastTick, int elapsed)
        {
            if (elapsed <= 0) return 0;
            int phase = ((lastTick % TicksPerSecond) + TicksPerSecond) % TicksPerSecond;
            return ((long)phase + elapsed) / TicksPerSecond;
        }

        /// <summary>Priester anwesend (0.7.2, Abnahme Lauf 2 R7): nach dem Tod des Priesters zeigt das native Feld
        /// "anwesende Arbeiter" (+0x1F6) noch ~2 s lang 1. Darum zusätzlich die Einheit aus Arbeiterplatz 1 (+0x1FA) prüfen:
        /// existiert, lebt (AliveState IsAlive, Leben &gt; 0), ist ein Priester und gehört zu diesem Gebäude (+0x334).
        /// Ist Platz 1 leer (0), gilt nur das Feld (Verhalten 0.7.0/0.7.1). Feld 0 → nie anwesend.</summary>
        internal static bool PriestPresent(int presentWorkers, int workerId, bool unitFound, bool unitAlive, bool unitIsPriest, int unitWorkplace, int buildingId)
        {
            if (presentWorkers <= 0) return false;
            if (workerId <= 0) return true;
            return unitFound && unitAlive && unitIsPriest && unitWorkplace == buildingId;
        }

        /// <summary>Eine Kirche "brennt", wenn sie Kerzen hat UND ihr Priester anwesend ist. Nur dann gilt der Zuschlag,
        /// die längere Dauer und der Verbrauch.</summary>
        internal static bool Lit(int stock, bool priestPresent) => stock > 0 && priestPresent;

        /// <summary>Verbrauch über <paramref name="seconds"/> Spielsekunden: Fortschritt +seconds, je volle
        /// <paramref name="interval"/> eine Kerze. Ohne Priester ruht alles. Wird der Vorrat 0, fällt der Fortschritt auf 0.
        /// Rückgabe: verbrannte Kerzen.</summary>
        internal static int Burn(ref int stock, ref int progress, int seconds, int interval, bool priestPresent)
        {
            if (interval < 1) interval = 1;
            if (progress < 0) progress = 0;
            if (stock <= 0) { stock = 0; progress = 0; return 0; }
            if (!priestPresent || seconds <= 0) { if (progress >= interval) progress = interval - 1; return 0; }
            long total = (long)progress + seconds;
            long burned = total / interval;
            if (burned >= stock)
            {
                burned = stock;
                stock = 0;
                progress = 0;
                return (int)burned;
            }
            stock -= (int)burned;
            progress = (int)(total % interval);
            return (int)burned;
        }

        /// <summary>Test-/Debug-Füllung: amount &gt; 0 fügt hinzu (bis Höchstvorrat), amount == 0 leert.
        /// Fortschritt (0.7.1, Abnahme Lauf 1 R7): beim Leeren UND beim Auffüllen aus leerem Vorrat auf 0 – eine neu
        /// befüllte Kirche brennt ihre erste Kerze volle BrennSekunden lang. Beim Nachfüllen eines nicht leeren Vorrats
        /// läuft die angebrochene Kerze weiter (sie brennt ja schon).</summary>
        internal static void Fill(ref int stock, ref int progress, int amount, int capacity)
        {
            if (amount <= 0 || stock <= 0) { stock = 0; progress = 0; }
            if (amount <= 0) return;
            long n = (long)stock + amount;
            stock = n > capacity ? capacity : (int)n;
            if (progress < 0) progress = 0;
        }

        /// <summary>Tabellenzeile ohne lebendes Kirchengebäude dieser Identität (0.7.1, Abnahme Lauf 1 R8): Zeile mit
        /// Werten ≠ 0, deren Gebäude fehlt, gelöscht/zerstört ist (GlobalId 0, MarkedForDeletion/None), dessen ID von einem
        /// Gebäude mit anderer GlobalId belegt ist oder das kein Kirchengebäude mehr ist. Solche Zeilen werden geleert.</summary>
        internal static bool IsStale(uint entryGid, int stock, int progress, bool exists, uint liveGid, int liveType, bool liveDead) =>
            entryGid != 0 && (stock != 0 || progress != 0) &&
            (!exists || liveGid == 0 || liveGid != entryGid || SizeOf(liveType) < 0 || liveDead);

        /// <summary>Abdeckungszuschlag eines Spielers in Prozentpunkten: Summe je Größe von
        /// BonusPoints[g] · brennend[g] / alle[g] (Anteil der Gebäude dieser Größe mit Kerzen), in Hundertsteln addiert und
        /// abgerundet. Ohne brennendes Gebäude 0 (= Vanilla).</summary>
        internal static int CoverageBonus(int[] total, int[] lit, Settings s)
        {
            long hundredths = 0;
            for (int g = 0; g < Sizes; g++)
            {
                if (total[g] <= 0 || lit[g] <= 0) continue;
                int l = lit[g] > total[g] ? total[g] : lit[g];
                hundredths += (long)s.BonusPoints[g] * 100 * l / total[g];
            }
            return (int)(hundredths / 100);
        }

        /// <summary>Was die Stelle H2 aus dem nativen Prozentwert macht (Referenz für Test und Diagnose).</summary>
        internal static int ApplyBonus(int percent, int bonus) => bonus <= 0 ? percent : (percent + bonus > 100 ? 100 : percent + bonus);
    }
}
