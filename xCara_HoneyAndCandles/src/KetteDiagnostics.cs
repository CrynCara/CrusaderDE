// Öffentliche, nur lesende Diagnose der Kerzenkette (0.8.0) für andere Plugins (z. B. BienenstockAbnahme). Threadsicher.
using System.Collections.Generic;
using System.Threading;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    public static class KetteDiagnostics
    {
        /// <summary>Native Stellen "CandleChain" aktiv.</summary>
        public static bool IsInstalled => Kette.IsInstalled;
        /// <summary>Stellen, Lagerwaren und beide Tabellen bereit (Bereitschaft für die Einigung).</summary>
        public static bool IsReady => Kette.IsReady;
        /// <summary>In der laufenden Mission zugelassen.</summary>
        public static bool MissionActive => Kette.MissionActive;
        /// <summary>Aktiv-Schalter im nativen Datenblock (setzt der Tick).</summary>
        public static bool StubsActive => Kette.StubsActive;
        public static string FeatureId => Kette.FeatureId;
        public static string InstallSummary => Kette.InstallSummary;
        public static string WaxGoodId => Kette.WaxId;
        public static string CandleGoodId => Kette.CandleId;
        public static int WaxStackSize => Kette.WaxStack;
        public static int CandleStackSize => Kette.CandleStack;
        public static bool WaxRegistered => Kette.Wax != null;
        public static bool CandlesRegistered => Kette.Candles != null;

        // Einstellungen
        /// <summary>Honig je Kampagnen-Ladung (3 getragene Stücke); im Gefecht/Mehrspieler im Mittel das 1,5-Fache.</summary>
        public static int HoneyPerLoad => Kette.Current.HoneyPerLoad;
        public static int WaxPerLoad => Kette.Current.WaxPerLoad;
        public static int HoneySeconds => Kette.Current.HoneySeconds;
        public static int WaxSeconds => Kette.Current.WaxSeconds;
        /// <summary>Kerzen je abgeliefertem Stück des Brauers (1 Wachs → native Ausbeute 0x18D940(unit,1,1) Stück).</summary>
        public static int CandlesPerWax => Kette.Current.CandlesPerWax;
        public static int WaxNeedPerPiece => Kette.WaxNeed;
        public static int CandleNeedPerPiece => Kette.CandleNeed;

        // Zähler der Simulation (seit Prozessstart)
        public static long WithdrawEvents => Interlocked.Read(ref Kette.WithdrawEvents);
        public static long WaxWithdrawn => Interlocked.Read(ref Kette.WaxWithdrawn);
        public static long WithdrawFailed => Interlocked.Read(ref Kette.WithdrawFailed);
        public static long DepositEvents => Interlocked.Read(ref Kette.DepositEvents);
        public static long CandlesBooked => Interlocked.Read(ref Kette.CandlesBooked);
        public static long CandlesToBuffer => Interlocked.Read(ref Kette.CandlesToBuffer);
        public static long CandlesFromBuffer => Interlocked.Read(ref Kette.CandlesFromBuffer);
        public static long CandlesLost => Interlocked.Read(ref Kette.CandlesLost);
        public static long WaxArrivalPieces => Interlocked.Read(ref Kette.WaxArrivalPieces);
        public static long WaxBooked => Interlocked.Read(ref Kette.WaxBooked);
        public static long WaxToBuffer => Interlocked.Read(ref Kette.WaxToBuffer);
        public static long WaxFromBuffer => Interlocked.Read(ref Kette.WaxFromBuffer);
        public static long WaxLost => Interlocked.Read(ref Kette.WaxLost);
        public static long Refreshes => Interlocked.Read(ref Kette.Refreshes);
        public static long ExchangeFailures => Interlocked.Read(ref Kette.ExchangeFailures);
        public static string LastFailure => Kette.LastFailure;
        /// <summary>Wachs-Ladungen, die Imker bereitgestellt bekamen, bzw. Wachs-Fenster ohne Ladung (KI/Kette aus).</summary>
        public static long WaxLoadsArmed => Honig.WaxLoadsArmed;
        public static long WaxSlotsSkipped => Honig.WaxSlotsSkipped;
        public static long HoneyUnitsBooked => Honig.HoneyUnitsBooked;
        /// <summary>0.8.1: Honig-Ladungen bereitgestellt; Fenster ohne Ladung mangels Ziel (Kornspeicher bzw. Wachsfeld).</summary>
        public static long HoneyLoadsArmed => Honig.HoneyLoadsArmed;
        public static long HoneySlotsNoTarget => Honig.HoneySlotsNoTarget;

        // ---- Lager-Panel (0.9.0)
        public static bool StockpileSectionRegistered => StockpileUi.SectionRegistered;
        public static bool StockpileSectionShown => StockpileUi.SectionShown;
        public static string StockpileSectionText => StockpileUi.Text;

        // ---- Stufe B (0.9.0): Priester holt Kerzen
        public static bool PriestFetchConfigured => Kette.Current.PriestFetch;
        public static int FetchBelowPercent => Kette.Current.FetchBelowPercent;
        /// <summary>Holschalter im nativen Datenblock (Kette aktiv, PriesterHolt, Kirchen nehmen an).</summary>
        public static bool FetchActive => Kette.FetchActive;
        public static long PriestStarts => Interlocked.Read(ref Kette.PriestStarts);
        /// <summary>0.13.0: KI-Wachs je KI-Spieler (Stand der letzten Auffrischung) und Auffrischungen mit gesperrtem KI-Wachs.</summary>
        public static string AiWaxState => Kette.AiWaxState;
        public static long AiWaxBlockedRefreshes => Interlocked.Read(ref Kette.AiWaxBlockedRefreshes);
        /// <summary>0.14.0: KI-Verkauf über die AIC-Grenze (seit Prozessstart).</summary>
        public static long AiWaxSold => Interlocked.Read(ref Kette.AiWaxSold);
        public static long AiCandlesSold => Interlocked.Read(ref Kette.AiCandlesSold);
        public static long AiSellGold => Interlocked.Read(ref Kette.AiSellGold);
        public static long AiSales => Interlocked.Read(ref Kette.AiSales);
        public static long AiSellFailed => Interlocked.Read(ref Kette.AiSellFailed);
        public static long PriestArrivals => Interlocked.Read(ref Kette.PriestArrivals);
        public static long CandlesFetched => Interlocked.Read(ref Kette.CandlesFetched);
        public static long PriestDeliveries => Interlocked.Read(ref Kette.PriestDeliveries);
        public static long CandlesDelivered => Interlocked.Read(ref Kette.CandlesDelivered);
        public static long PriestAborts => Interlocked.Read(ref Kette.PriestAborts);
        public static long CandlesLostOnWay => Interlocked.Read(ref Kette.CandlesLostOnWay);
        public static long PriestEmptyPickups => Interlocked.Read(ref Kette.PriestEmptyPickups);
        public static long ChurchTargetsWritten => Interlocked.Read(ref Kette.ChurchTargetsWritten);
        /// <summary>Stub-Zähler: Holgang begonnen / Priester holte schon / Wegziel Lagerfeld / Feld verloren / Ankunft.</summary>
        public static int StubPriestStart => Kette.Counter(KetteStubs.CPriestStart);
        public static int StubPriestBusy => Kette.Counter(KetteStubs.CPriestBusy);
        public static int StubPriestRetarget => Kette.Counter(KetteStubs.CPriestRetarget);
        public static int StubPriestLost => Kette.Counter(KetteStubs.CPriestLost);
        public static int StubPriestArrive => Kette.Counter(KetteStubs.CPriestArrive);
        /// <summary>Laufende Holgänge: "Einheit:Phase:Kirche:Feld:getragen" je Eintrag.</summary>
        public static string Priests
        {
            get
            {
                var parts = new List<string>();
                foreach (KetteLogic.Fetch f in Kette.PriestSnapshot) parts.Add(f.Unit + ":" + f.Phase + ":" + f.Church + ":" + f.Sector + ":" + f.Carried);
                return string.Join(" ", parts);
            }
        }
        /// <summary>Phase des Holgangs einer Einheit (0 = keiner).</summary>
        public static int PriestPhase(int unit)
        {
            foreach (KetteLogic.Fetch f in Kette.PriestSnapshot) if (f.Unit == unit) return f.Phase;
            return 0;
        }

        /// <summary>Nur Abnahme (Kerzen.TestVorrat = true, Einzelspieler): Kerzen ins Lager des Spielers legen. Nur innerhalb
        /// der Simulation (AutomationRun.InSimulation) aufrufen. Rückgabe: eingelagert.</summary>
        public static int TestPutCandles(int player, int amount) => Kette.TestPutCandles(player, amount);
        /// <summary>Wie <see cref="TestPutCandles"/> für Wachs.</summary>
        public static int TestPutWax(int player, int amount) => Kette.TestPutWax(player, amount);

        // ---- Lager-Stapelgrafik (0.9.1)
        public static bool StackArtRegistered => StackArt.Registered;
        public static int StackArtFrames => StackArt.Frames;
        public static long StackArtRepainted => Interlocked.Read(ref StackArt.Repainted);
        /// <summary>Je belegtem Feld "ID w|k:eigene/alle Kacheln" (Unity, je Sekunde).</summary>
        public static string StackArtStatus => StackArt.Status + " | polls " + Interlocked.Read(ref StackArt.Polls) + "/" +
                                               Interlocked.Read(ref StackArt.PollRuns) + " " + StackArt.PollNote;
        public static int SectorClaim(int buildingId) => Kette.SectorClaim(buildingId);
        public static long WaxSlotsNoTarget => Honig.WaxSlotsNoTarget;

        /// <summary>Aktueller Lagerbestand (Wachs oder Kerzen) des Spielers, −1 wenn unbekannt. Nur mit gehaltenem Engine-Monitor
        /// (z. B. in AutomationRun.InSimulation); sonst −1.</summary>
        public static int StockNow(bool wax, int player)
        {
            var good = wax ? Kette.Wax : Kette.Candles;
            if (good == null || player < 1 || player > 8) return -1;
            try { return good.TryGetStock(player, out APIShared.Goods.GoodsBalance b, out _) ? b.Quantity : -1; }
            catch { return -1; }
        }

        // Zähler der Stubs (nativer Datenblock, seit Missionsstart/Laden)
        public static int HiveFindHits => Kette.Counter(KetteStubs.CHiveFindHit);
        public static int HiveFindMisses => Kette.Counter(KetteStubs.CHiveFindMiss);
        public static int HiveRoomAdmitted => Kette.Counter(KetteStubs.CHiveRoomOk);
        public static int HiveRoomUnknown => Kette.Counter(KetteStubs.CHiveRoomUnknown);
        public static int HiveRoomRefused => Kette.Counter(KetteStubs.CHiveRoomRefused);
        public static int HiveMessages => Kette.Counter(KetteStubs.CHiveMessage);
        public static int WaxFindHits => Kette.Counter(KetteStubs.CWaxFindHit);
        public static int WaxFindMisses => Kette.Counter(KetteStubs.CWaxFindMiss);
        public static int PickupsAdmitted => Kette.Counter(KetteStubs.CPickupOk);
        public static int PickupsRefused => Kette.Counter(KetteStubs.CPickupRefused);
        public static int WithdrawsRecorded => Kette.Counter(KetteStubs.CWithdraw);
        public static int CandleFindHits => Kette.Counter(KetteStubs.CCandleFindHit);
        public static int CandleFindMisses => Kette.Counter(KetteStubs.CCandleFindMiss);
        public static int DepositsAdmitted => Kette.Counter(KetteStubs.CDepositOk);
        public static int DepositsUnknownSector => Kette.Counter(KetteStubs.CDepositUnknown);
        public static int DepositsRefused => Kette.Counter(KetteStubs.CDepositRefused);
        public static int RingRecorded => Kette.Counter(KetteStubs.Recorded);
        public static int RingOverflow => Kette.Counter(KetteStubs.Overflow);
        public static int RingPending => Kette.RingPending;
        public static int SavedPending => Kette.SavedPendingCount;

        private static Snapshot _current;
        /// <summary>Stand der letzten Spielsekunde (null direkt nach Missionsstart/Laden).</summary>
        public static Snapshot Current => Volatile.Read(ref _current);
        internal static void Publish(Snapshot s) => Volatile.Write(ref _current, s);

        public sealed class Snapshot
        {
            private readonly int[] _wax, _candles;
            internal Snapshot(int tick, int[] wax, int[] candles, IReadOnlyList<SectorInfo> sectors, IReadOnlyList<CandleMakerInfo> makers,
                IReadOnlyList<HiveTarget> hives)
            { Tick = tick; _wax = wax; _candles = candles; Sectors = sectors; CandleMakers = makers; Hives = hives; }
            public int Tick { get; }
            /// <summary>Wachs im Lager des Spielers 1–8 (−1 = unbekannt).</summary>
            public int WaxStock(int player) => player >= 1 && player <= 8 ? _wax[player] : -1;
            public int CandleStock(int player) => player >= 1 && player <= 8 ? _candles[player] : -1;
            public IReadOnlyList<SectorInfo> Sectors { get; }
            public IReadOnlyList<CandleMakerInfo> CandleMakers { get; }
            public IReadOnlyList<HiveTarget> Hives { get; }
        }

        public sealed class SectorInfo
        {
            internal SectorInfo(int id, int owner, int claim, int wax, int candles, int roomWax, int roomCandle, int availWax)
            { BuildingId = id; OwnerPlayerId = owner; Claim = claim; Wax = wax; Candles = candles; RoomWax = roomWax; RoomCandles = roomCandle; AvailableWax = availWax; }
            public int BuildingId { get; }
            public int OwnerPlayerId { get; }
            /// <summary>0 frei, 1 Wachs, 2 Kerzen, 3 blockiert (native Ware oder fremd).</summary>
            public int Claim { get; }
            public int Wax { get; }
            public int Candles { get; }
            /// <summary>Restplatz/-bestand in der Stub-Tabelle (nach Reservierungen dieser Sekunde).</summary>
            public int RoomWax { get; }
            public int RoomCandles { get; }
            public int AvailableWax { get; }
        }

        public sealed class CandleMakerInfo
        {
            internal CandleMakerInfo(int id, uint gid, int owner, int required, int present, int workerId, int workerState, int carrying,
                int source, int target, int buffered)
            {
                BuildingId = id; GlobalId = gid; OwnerPlayerId = owner; WorkersRequired = required; WorkersPresent = present; WorkerUnitId = workerId;
                WorkerState = workerState; WorkerCarrying = carrying; WaxSourceSector = source; CandleTargetSector = target; BufferedCandles = buffered;
            }
            public int BuildingId { get; }
            public uint GlobalId { get; }
            public int OwnerPlayerId { get; }
            public int WorkersRequired { get; }
            public int WorkersPresent { get; }
            /// <summary>Brauer (Einheit) oder 0.</summary>
            public int WorkerUnitId { get; }
            /// <summary>Zustand des Brauers (1 wartet, 2 zum Lager, 3 trägt Wachs heim, 5/6 drinnen, 7/8 bringt Kerzen), −1 ohne.</summary>
            public int WorkerState { get; }
            public int WorkerCarrying { get; }
            public int WaxSourceSector { get; }
            public int CandleTargetSector { get; }
            public int BufferedCandles { get; }
        }

        public sealed class HiveTarget
        {
            internal HiveTarget(int id, uint gid, int owner, int target) { BuildingId = id; GlobalId = gid; OwnerPlayerId = owner; WaxTargetSector = target; }
            public int BuildingId { get; }
            public uint GlobalId { get; }
            public int OwnerPlayerId { get; }
            public int WaxTargetSector { get; }
        }
    }
}
