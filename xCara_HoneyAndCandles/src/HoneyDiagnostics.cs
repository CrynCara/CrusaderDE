// Read-only Diagnose für das Abnahme-Plugin (und Logs). Nichts hier verändert den Spielzustand.
using System.Collections.Generic;
using System.Threading;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    /// <summary>Read-only view of the beehive honey production. Thread-safe; values are copied once per
    /// game second by the simulation tick and published as an immutable snapshot.</summary>
    public static class HoneyDiagnostics
    {
        /// <summary>NativeStorage owner GUID of the honey good.</summary>
        public const string OwnerGuid = Plugin.Guid;
        /// <summary>NativeStorage local good ID of honey (Granary pool).</summary>
        public const string GoodId = Honig.GoodId;

        private static HoneySnapshot _current;
        private static int _interval, _bufferMax;

        /// <summary>True when the good, the beehive state table and the tick are registered.</summary>
        public static bool IsActive => Honig.IsActive;
        /// <summary>Configured production interval in game seconds (read at game start).</summary>
        public static int IntervalSeconds => Volatile.Read(ref _interval);
        /// <summary>Configured maximum buffer per beehive (read at game start).</summary>
        public static int BufferMax => Volatile.Read(ref _bufferMax);
        /// <summary>Latest snapshot of the running mission, or null before the first production second
        /// of the current mission (also right after a mission start or load).</summary>
        public static HoneySnapshot Current => Volatile.Read(ref _current);

        // ---- Honig essen (0.3.0). Live-Werte aus dem Datenblock der Nahrungs-Stubs; atomare Int32-Lesungen, jeder Thread.
        // Startwert nach Missionsstart/Laden: alles 0 (erster Schritt nach dem Laden sieht keinen Honig).

        /// <summary>True when the native food sites (P1–P3) are installed, the honey settlement tick and the
        /// popularity subscription are registered (config Honig.Essbar) and honey eating is admitted for the current
        /// mission (single player: local readiness; multiplayer: APIShared SimulationAgreement).</summary>
        public static bool FoodActive => HonigEssen.IsActive;
        /// <summary>True when the native food sites are installed (even if the runtime did not start).</summary>
        public static bool FoodSitesInstalled => HonigEssen.IsPatched;
        /// <summary>Extra popularity in internal units (25 = 1 shown point) for five food types on top of the
        /// native four-type value (default 75 → 100).</summary>
        public static int VarietyBonusFifthType => HonigEssen.VarietyBonusFifthType;
        /// <summary>Honey units a player (1–8) ate since the mission start/load (counted by the native eat stub).</summary>
        public static int HoneyEaten(int playerId) => HonigEssen.Read(HonigEssenStubs.Eaten, playerId);
        /// <summary>Eaten honey not yet withdrawn from NativeStorage (withdrawn at the next simulation tick; normally 0 or 1).</summary>
        public static int HoneyDebt(int playerId) => HonigEssen.Read(HonigEssenStubs.Debt, playerId);
        /// <summary>Honey the native food code may still eat this step (Granary stock − debt; 0 = honey does not count as a type).</summary>
        public static int HoneyEdible(int playerId) => HonigEssen.Read(HonigEssenStubs.Edible, playerId);
        /// <summary>Food types in stock incl. honey (native 0x20A0) as set by the last settlement tick (0..5).</summary>
        public static int FoodTypeCount(int playerId) => HonigEssen.Read(HonigEssenStubs.Types, playerId);
        /// <summary>Food types at the player's last eating event incl. honey (0..5); the native variety field holds at most 4.</summary>
        public static int TrueFoodVariety(int playerId) => HonigEssen.Read(HonigEssenStubs.TrueTypes, playerId);
        /// <summary>Extra popularity added at the player's last popularity calculation (0 or VarietyBonusFifthType).</summary>
        public static int LastVarietyBonus(int playerId) => HonigEssen.Read(HonigEssenStubs.LastBonus, playerId);
        /// <summary>Honey withdrawn from Granaries for eating since game start (process counter, not saved).</summary>
        public static long TotalHoneyWithdrawn => HonigEssen.Withdrawn;
        /// <summary>Eaten honey whose Granary vanished before withdrawal (debt dropped; process counter).</summary>
        public static long TotalHoneyDebtForgiven => HonigEssen.Forgiven;

        // ---- Honig-Oberfläche und "Honig nicht essen" (0.4.0)

        /// <summary>True when the player (1–8) switched honey eating off ("don't eat honey"). Simulation state, set only by
        /// the authenticated Chore on every peer, saved with the game (record BienenstockDE.HonigEssen v2, entry
        /// "forbidden") and restored in the first settlement tick after a load. While true, HoneyEdible is 0, so honey
        /// is neither eaten nor counted as a food type or in the food total. False outside missions.</summary>
        public static bool HoneyEatingForbidden(int playerId) => HonigEssen.IsForbidden(playerId);
        /// <summary>Executed "don't eat honey" Chores since game start (process counter, not saved).</summary>
        public static long HoneyToggleCommandsExecuted => HonigEssen.ToggleCount;
        /// <summary>True when the stable authenticated Chore route "honey-edible" v1 is registered.</summary>
        public static bool HoneyToggleChannelRegistered => HonigSchalter.IsRegistered;
        /// <summary>True when the honey section is registered for the Granary panel (APIShared BuildingPanelSections).</summary>
        public static bool GranarySectionRegistered => HonigUi.GranarySectionRegistered;
        /// <summary>True while the honey section is shown in an open Granary panel (Unity thread value).</summary>
        public static bool GranarySectionShown => HonigUi.GranarySectionShown;
        /// <summary>Text currently shown by the Granary honey section, or null (Unity thread value).</summary>
        public static string GranarySectionText => HonigUi.GranaryText;
        /// <summary>True once the food report column of the XAML patch (xCaraHoneyFoodColumn, EatingHoney button,
        /// stop image, count) was found in the current HUD_Buildings instance.</summary>
        public static bool FoodReportColumnFound => HonigUi.FoodColumnFound;
        /// <summary>True while the food report (sub mode 75) is open and the honey column is visible.</summary>
        public static bool FoodReportColumnVisible => HonigUi.FoodColumnVisible;
        /// <summary>Count text currently shown in the honey column of the food report, or null.</summary>
        public static string FoodReportCountText => HonigUi.FoodCountText;
        /// <summary>True while the stop image over the honey column is visible.</summary>
        public static bool FoodReportStopImageVisible => HonigUi.FoodStopVisible;

        // ---- Sichtbarer Imker (0.5.0, Config Honig.Arbeiter). Prozesszähler (nicht gespeichert), jeder Thread.

        /// <summary>True when the visible-beekeeper mode is running: one dairy-farmer worker (chimp 14) per beehive
        /// carries the honey to a Granary; production needs a present worker. False = old timer mode (direct deposit).</summary>
        public static bool WorkerMode => Honig.WorkerMode;
        /// <summary>True when the native worker sites are installed and the tables 0x2E5F78/0x2E4FB8 are still patched
        /// (false after a fallback to the timer mode; the deposit site 0x137371 then stays and passes everything through).</summary>
        public static bool WorkerSitesInstalled => Imker.IsInstalled && Imker.TablesActive;
        /// <summary>Pieces dropped by the native stub because the worker's type-102 workplace had a foreign GlobalId (never cheese).</summary>
        public static int ArrivalsDroppedForeignHive => Imker.RingDropped;
        /// <summary>Delivered honey above the reserved base load, i.e. honey created by the production bonus (booked since 0.5.3; info only).</summary>
        public static long ArrivalsExcess => Honig.ArrivalsExcess;
        /// <summary>Reserved load honey never delivered (fear shortfall, worker died); expired at the next pickup.</summary>
        public static long LoadHoneyExpired => Honig.InFlightExpired;
        /// <summary>Honey per load armed for the worker (native yield base 3; production modifiers may change the actual carry).</summary>
        public static int HoneyPerLoad => Imker.LoadSize;
        /// <summary>Honey actually delivered by the most recently finished load (any beehive; native yield with fear factor
        /// and production bonus), 0 before the first finished load. Process value, diagnostics only.</summary>
        public static int LastCarried => Honig.LastCarried;
        /// <summary>Loads made ready for a beekeeper (building counter +0x1A8 set) since game start.</summary>
        public static long LoadsArmed => Honig.LoadsArmed;
        /// <summary>Loads a beekeeper picked up (counter cleared by the worker) since game start.</summary>
        public static long LoadsPickedUp => Honig.LoadsPickedUp;
        /// <summary>Honey units delivered by beekeepers and recorded by the native stub since the mission start/load.</summary>
        public static int ArrivalsRecorded => Imker.RingRecorded;
        /// <summary>Recorded arrivals not yet booked (applied at the next simulation tick; normally 0), including arrivals
        /// restored from a save that were not yet applied.</summary>
        public static int ArrivalsPending => Imker.RingPending + Imker.SavedPendingCount;
        /// <summary>Arrivals lost because the native ring was full (should stay 0).</summary>
        public static int ArrivalRingOverflow => Imker.RingOverflow;
        /// <summary>Honey units arrived via beekeepers and processed by the tick since game start.</summary>
        public static long HoneyArrived => Honig.HoneyArrived;
        /// <summary>Arrived honey booked into a Granary (NativeStorage) since game start.</summary>
        public static long ArrivalsApplied => Honig.ArrivalsApplied;
        /// <summary>Arrived honey that found no Granary space and went back into its beehive buffer.</summary>
        public static long ArrivalsReturnedToHive => Honig.ArrivalsReturned;
        /// <summary>Arrived honey lost (no space and the beehive is gone).</summary>
        public static long ArrivalsLost => Honig.ArrivalsLost;

        internal static void Configure(int interval, int bufferMax)
        {
            Volatile.Write(ref _interval, interval);
            Volatile.Write(ref _bufferMax, bufferMax);
        }

        internal static void Publish(HoneySnapshot snapshot) => Volatile.Write(ref _current, snapshot);

        /// <summary>Immutable state at one production second.</summary>
        public sealed class HoneySnapshot
        {
            private readonly int[] _perPlayer;
            internal HoneySnapshot(int mapTick, int[] perPlayer, IReadOnlyList<BeehiveHoney> beehives,
                IReadOnlyList<GranaryHoney> granaries, long totalProduced, long totalDeposited, string lastFailure)
            {
                MapTick = mapTick; _perPlayer = perPlayer; Beehives = beehives; Granaries = granaries;
                TotalProduced = totalProduced; TotalDeposited = totalDeposited; LastFailure = lastFailure;
            }
            /// <summary>Living Granaries of players 1–8 in ascending building ID with their honey (0.4.0).</summary>
            public IReadOnlyList<GranaryHoney> Granaries { get; }
            /// <summary>Honey in one Granary (building ID; GlobalId 0 = not checked); -1 if unknown or not a living Granary.</summary>
            public int HoneyInGranary(int buildingId, uint globalId = 0)
            {
                foreach (GranaryHoney g in Granaries)
                    if (g.BuildingId == buildingId) return globalId == 0 || g.GlobalId == globalId ? g.Honey : -1;
                return -1;
            }
            /// <summary>Native map tick of this snapshot.</summary>
            public int MapTick { get; }
            /// <summary>Honey of a player (1–8) in all his Granaries (NativeStorage ledger); -1 if unreadable.</summary>
            public int HoneyInGranaries(int playerId) => playerId >= 1 && playerId <= 8 ? _perPlayer[playerId] : -1;
            /// <summary>Completed, living beehives in ascending building ID.</summary>
            public IReadOnlyList<BeehiveHoney> Beehives { get; }
            /// <summary>Honey produced since game start (process counter, not saved).</summary>
            public long TotalProduced { get; }
            /// <summary>Honey deposited into Granaries since game start (process counter, not saved).</summary>
            public long TotalDeposited { get; }
            /// <summary>Last refused observation/exchange within the current log minute, or null.</summary>
            public string LastFailure { get; }
        }

        /// <summary>Honey in one Granary at a production second.</summary>
        public sealed class GranaryHoney
        {
            internal GranaryHoney(int buildingId, uint globalId, int ownerPlayerId, int honey)
            {
                BuildingId = buildingId; GlobalId = globalId; OwnerPlayerId = ownerPlayerId; Honey = honey;
            }
            /// <summary>One-based building ID.</summary>
            public int BuildingId { get; }
            /// <summary>Native GlobalId.</summary>
            public uint GlobalId { get; }
            /// <summary>Owner player 1–8.</summary>
            public int OwnerPlayerId { get; }
            /// <summary>Honey in this Granary (NativeStorage allocation); -1 if unreadable.</summary>
            public int Honey { get; }
        }

        /// <summary>Honey state of one beehive.</summary>
        public sealed class BeehiveHoney
        {
            internal BeehiveHoney(int buildingId, uint globalId, int ownerPlayerId, int buffered, int progressSeconds, int intervalSeconds,
                int workersRequired = 0, int workersPresent = 0, int workerUnitId = 0, int workerCarrying = -1, int workerState = -1,
                int loadReadyCounter = 0, bool loadArmed = false, int nextLoadKind = 0, int carryingLoadKind = 0, int inFlightHoney = 0, int lastCarried = 0)
            {
                BuildingId = buildingId; GlobalId = globalId; OwnerPlayerId = ownerPlayerId;
                Buffered = buffered; ProgressSeconds = progressSeconds; IntervalSeconds = intervalSeconds;
                WorkersRequired = workersRequired; WorkersPresent = workersPresent; WorkerUnitId = workerUnitId;
                WorkerCarrying = workerCarrying; WorkerState = workerState; LoadReadyCounter = loadReadyCounter;
                LoadArmed = loadArmed; NextLoadKind = nextLoadKind; CarryingLoadKind = carryingLoadKind; InFlightHoney = inFlightHoney;
                LastCarried = lastCarried;
            }
            /// <summary>Honey delivered by this beehive's last finished load (0 = none yet since game start).</summary>
            public int LastCarried { get; }
            /// <summary>Honey taken from the buffer for armed/carried loads and not yet booked into a Granary.</summary>
            public int InFlightHoney { get; }
            /// <summary>Native workers required (+0x1F4): 1 in worker mode, 0 in timer mode.</summary>
            public int WorkersRequired { get; }
            /// <summary>Native workers present (+0x1F6). Production only runs while this is &gt; 0 (worker mode).</summary>
            public int WorkersPresent { get; }
            /// <summary>Unit ID of the beekeeper (slot 1, verified link to this beehive), 0 if none.</summary>
            public int WorkerUnitId { get; }
            /// <summary>Goods the beekeeper carries now (unit +0x384), -1 without a beekeeper.</summary>
            public int WorkerCarrying { get; }
            /// <summary>Native AI state of the beekeeper (1 waiting at the hive, 4 picked up, 5 walking/delivering, 2 going home), -1 without one.</summary>
            public int WorkerState { get; }
            /// <summary>Native "load ready" counter (+0x1A8, the dairy cheese counter) of the beehive: 1 = a load waits for pickup.</summary>
            public int LoadReadyCounter { get; }
            /// <summary>True between arming a load and seeing its pickup.</summary>
            public bool LoadArmed { get; }
            /// <summary>Kind of the next load: 0 honey, 1 wax (wax trips not built yet, always 0).</summary>
            public int NextLoadKind { get; }
            /// <summary>Kind of the load being carried (latched at pickup): 0 honey, 1 wax.</summary>
            public int CarryingLoadKind { get; }
            /// <summary>One-based building ID.</summary>
            public int BuildingId { get; }
            /// <summary>Native GlobalId.</summary>
            public uint GlobalId { get; }
            /// <summary>Owner player 1–8.</summary>
            public int OwnerPlayerId { get; }
            /// <summary>Honey waiting in the beehive (no Granary or no free space).</summary>
            public int Buffered { get; }
            /// <summary>Game seconds towards the next honey (0..IntervalSeconds; equal = waiting for buffer space).</summary>
            public int ProgressSeconds { get; }
            /// <summary>Production interval in game seconds.</summary>
            public int IntervalSeconds { get; }
        }
    }
}
