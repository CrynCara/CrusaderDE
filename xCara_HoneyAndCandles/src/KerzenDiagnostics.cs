// Read-only Diagnose des Kerzenziehers (0.6.0) für das Abnahme-Plugin und Logs. Nichts hier verändert den Spielzustand.
using System.Collections.Generic;
using System.Threading;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    /// <summary>Read-only view of the candle maker (a tagged brewery). Thread-safe; the building list is copied once
    /// per game second by the simulation tick and published as an immutable snapshot.</summary>
    public static class CandleMakerDiagnostics
    {
        /// <summary>Native base type of the variant (STRUCT_BREWERS_WORKSHOP).</summary>
        public const int BaseBuildingType = (int)Kerzen.BaseType;
        /// <summary>Build-menu icon index of the "Kerzenzieher" button (buildButtons/BuildIconLists).</summary>
        public const int ButtonIconNumber = KerzenUi.IconNumber;
        /// <summary>Build-menu page of the button (6 = food processing).</summary>
        public const int ButtonScreenRow = KerzenUi.ScreenRow;
        /// <summary>BuildingStates table (owner xcara.bienenstockde) and its save record.</summary>
        public const string TableId = Kerzen.TableId, SaveRecordId = Kerzen.SaveId;
        /// <summary>Hold window for new human breweries in native map ticks (40 = 1 s).</summary>
        public const int HoldTicks = Kerzen.HoldTicks;

        /// <summary>True when the table, the simulation tick, the spawn observer and the lifecycle observer are registered
        /// (config Kerzen.Aktiv).</summary>
        public static bool IsActive => Kerzen.IsActive;
        /// <summary>True when the feature is admitted for the current mission (single player: local readiness;
        /// multiplayer: APIShared SimulationAgreement, feature ID <see cref="FeatureId"/>).</summary>
        public static bool Admitted => Kerzen.Admission.Active;
        /// <summary>SimulationAgreement feature ID (contains the hold window).</summary>
        public static string FeatureId => Kerzen.FeatureId;

        /// <summary>Building IDs currently published as candle makers (what paint and panel see), ascending.</summary>
        public static int[] TaggedBuildingIds => Kerzen.PublishedIds();
        /// <summary>True when the living building with this ID is a candle maker (published table + live GlobalId).</summary>
        public static bool IsCandleMaker(int buildingId) => Kerzen.IsCandleMaker(buildingId);
        /// <summary>Raw BuildingStates values of a building identity: request (0/1) and state (0 open, 1 candle maker,
        /// 2 refused). -1 when the table is not registered.</summary>
        public static int RequestValue(int buildingId, uint globalId) => Kerzen.Table == null ? -1 : Kerzen.Table.GetValue(buildingId, globalId, Kerzen.ValueRequest);
        /// <summary>See <see cref="RequestValue"/>.</summary>
        public static int StateValue(int buildingId, uint globalId) => Kerzen.Table == null ? -1 : Kerzen.Table.GetValue(buildingId, globalId, Kerzen.ValueState);

        /// <summary>Candle makers at the last scan (one game second), with their native worker fields; null before the
        /// first scan of the process.</summary>
        public static IReadOnlyList<CandleMakerInfo> CandleMakers => Volatile.Read(ref _list);
        /// <summary>Human breweries still in the hold window at the last scan.</summary>
        public static int HeldBreweries => Volatile.Read(ref _held);

        // ---- Process counters (not saved)
        /// <summary>New human breweries that started with worker demand 0 (hold).</summary>
        public static long Holds => Interlocked.Read(ref Kerzen.Holds);
        /// <summary>Holds ended without a tag (demand restored; normal brewery). Counted when the hold ENDS, i.e. about
        /// <see cref="HoldTicks"/> after placement (5 game seconds), not at placement.</summary>
        public static long HoldsReleased => Interlocked.Read(ref Kerzen.HoldsReleased);
        /// <summary>Ticks in which a held brewery had demand/missing above 0 again and the hold rewrote them (should stay 0).</summary>
        public static long HoldReapplied => Interlocked.Read(ref Kerzen.HoldReapplied);
        /// <summary>Holds dropped because the building vanished or was already a candle maker.</summary>
        public static long HoldsDropped => Interlocked.Read(ref Kerzen.HoldsDropped);
        /// <summary>Building IDs currently in the hold window (any thread).</summary>
        public static int[] HeldBuildingIds => Kerzen.HeldIds();
        /// <summary>Native worker fields of a living building, read through the Script Extender fields (correct offsets:
        /// a SE <c>GameBuilding*</c> starts 0x5C after the native record, so native +0x1F4/+0x1F6/+0x1F8/+0x1FA are SE
        /// 0x198/0x19A/0x19C/0x19E). False (all -1) if the building is not alive.</summary>
        public static bool TryGetWorkerFields(int buildingId, out int required, out int present, out int missing, out int workerId1) =>
            Kerzen.TryWorkerFields(buildingId, out required, out present, out missing, out workerId1);
        /// <summary>Unity thread: state of the Kerzenzieher button (enabled, visibility, brewer button, build screen, mode).</summary>
        public static string ButtonState() => KerzenUi.ButtonState();
        /// <summary>Times the brewery sketch (barrels) was hidden in a candle maker panel.</summary>
        public static long SketchHidden => Interlocked.Read(ref KerzenUi.SketchHidden);
        /// <summary>Tags applied (state 1).</summary>
        public static long Accepted => Interlocked.Read(ref Kerzen.Accepted);
        /// <summary>Tags refused because a worker was already assigned (state 2; stays a brewery).</summary>
        public static long Refused => Interlocked.Read(ref Kerzen.Refused);
        /// <summary>Times the tick had to write demand/missing 0 again on a candle maker.</summary>
        public static long DemandReapplied => Interlocked.Read(ref Kerzen.DemandReapplied);
        /// <summary>Demand values corrected after a load (candle maker → 0, held brewery saved with 0 → table value).</summary>
        public static long LoadRepairs => Interlocked.Read(ref Kerzen.LoadRepairs);
        /// <summary>Candle makers seen with a worker slot filled (should stay 0).</summary>
        public static long TaggedWithWorker => Interlocked.Read(ref Kerzen.TaggedWithWorker);
        /// <summary>Tag requests (authenticated Chores) this peer submitted / failed to submit.</summary>
        public static long RequestsSent => Interlocked.Read(ref Kerzen.RequestsSent);
        /// <summary>See <see cref="RequestsSent"/>.</summary>
        public static long RequestsFailed => Interlocked.Read(ref Kerzen.RequestsFailed);
        /// <summary>Last submission failure text, or null.</summary>
        public static string LastRequestFailure => Kerzen.LastRequestFailure;

        // ---- Presentation (Unity thread values)
        /// <summary>True when the Harmony patches (build screen, ButtonBuild, setUpInbuilding) are installed.</summary>
        public static bool UiPatchesInstalled => KerzenUi.PatchesInstalled;
        /// <summary>True when the XAML button was found and wired as buildButtons[413] in row 6 of the current HUD.</summary>
        public static bool ButtonWired => KerzenUi.ButtonWired;
        /// <summary>True while the local player places breweries as candle makers.</summary>
        public static bool PlacementModeActive => KerzenUi.PlacementMode;
        /// <summary>Times the placement mode was entered through the button.</summary>
        public static long PlacementModeEntered => Interlocked.Read(ref KerzenUi.ModeEntered);
        /// <summary>True once the game was seen placing the brewery in mode (MainControls.CurrentAction 5, CurrentSubAction 76).</summary>
        public static bool MapperInHandSeen => KerzenUi.MapperInHandSeen;
        /// <summary>Times the mode ended (cancel/StopAllPlacement, other tool or build command, page change, building panel,
        /// placement left).</summary>
        public static long PlacementModeEnded => Interlocked.Read(ref KerzenUi.ModeEnded);
        /// <summary>Reason of the last mode end (Unity thread value).</summary>
        public static string LastPlacementModeEnd => KerzenUi.LastModeEnd;
        /// <summary>True when the candle maker panel section is registered (BuildingPanelSections, brewery).</summary>
        public static bool PanelSectionRegistered => KerzenUi.SectionRegistered;
        /// <summary>True while the section is shown in an open panel.</summary>
        public static bool PanelSectionShown => KerzenUi.SectionShown;
        /// <summary>Times the panel title was set to "Kerzenzieher".</summary>
        public static long TitleApplied => Interlocked.Read(ref KerzenUi.TitleApplied);
        /// <summary>Title and text lines shown for candle makers.</summary>
        public static string PanelTitle => KerzenUi.Title;
        /// <summary>See <see cref="PanelTitle"/>.</summary>
        public static string PanelLine1 => KerzenUi.Line1;
        /// <summary>See <see cref="PanelTitle"/>.</summary>
        public static string PanelLine2 => KerzenUi.Line2;
        /// <summary>True when the placeholder art package (tile_workshops 865–1152) is registered.</summary>
        public static bool ArtRegistered => KerzenGrafik.ArtRegistered;
        /// <summary>Number of placeholder tile images loaded (288 expected).</summary>
        public static int ArtFrames => KerzenGrafik.ArtFrames;
        /// <summary>Per tagged building (Unity thread, checked once per real second): tiles of the building found on the map
        /// and how many of them currently show our placeholder (sprite name "BienenstockDE …"). False if the building was not
        /// checked yet. Expected: ours == tiles (16 for the 4x4 brewery).</summary>
        public static bool TryGetArtTiles(int buildingId, out int tiles, out int ours) => KerzenGrafik.TryArtState(buildingId, out tiles, out ours);
        /// <summary>Same for all tagged buildings as text "id:ours/tiles …" (Unity thread value).</summary>
        public static string ArtTileStatus => KerzenGrafik.ArtStatus;
        /// <summary>Tiles repainted by the plugin after a tag was published (the game repaints only tiles it reports as changed).</summary>
        public static long ArtTilesRepainted => Interlocked.Read(ref KerzenGrafik.Repainted);
        /// <summary>True when the build-preview paint registration is installed.</summary>
        public static bool PreviewRegistered => KerzenGrafik.PreviewRegistered;
        /// <summary>Preview tile paints replaced since game start.</summary>
        public static long PreviewPaints => Interlocked.Read(ref KerzenGrafik.PreviewPaints);

        private static IReadOnlyList<CandleMakerInfo> _list;
        private static int _held;

        internal static void PublishFromTick(int tagged, int held, List<CandleMakerInfo> list)
        {
            Volatile.Write(ref _held, held);
            Volatile.Write(ref _list, list.AsReadOnly());
        }

        /// <summary>One candle maker at a scan.</summary>
        public sealed class CandleMakerInfo
        {
            internal CandleMakerInfo(int id, uint gid, int owner, int required, int present, int missing, int worker1)
            {
                BuildingId = id; GlobalId = gid; OwnerPlayerId = owner; WorkersRequired = required;
                WorkersPresent = present; WorkersMissing = missing; WorkerId1 = worker1;
            }
            /// <summary>One-based building ID.</summary>
            public int BuildingId { get; }
            /// <summary>Native GlobalId.</summary>
            public uint GlobalId { get; }
            /// <summary>Owner player 1–8.</summary>
            public int OwnerPlayerId { get; }
            /// <summary>Native worker demand (+0x1F4); 0 expected.</summary>
            public int WorkersRequired { get; }
            /// <summary>Native workers present (+0x1F6); 0 expected.</summary>
            public int WorkersPresent { get; }
            /// <summary>Native missing workers (+0x1F8, read by the hiring list); 0 expected.</summary>
            public int WorkersMissing { get; }
            /// <summary>Unit ID in worker slot 1 (+0x1FA); 0 expected.</summary>
            public int WorkerId1 { get; }
        }
    }
}
