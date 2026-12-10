// Kirchen-Kerzen (0.7.0): Test-Quelle als authentifizierte Chore und read-only Diagnose für das Abnahme-Plugin.
//
// Test-Quelle (bis es Kerzen als Lagerware gibt, Plan 28): Route "church-candles-fill" v1, Besitzer xcara.bienenstockde,
// Paket { Protocol = 1, BuildingId, GlobalId, Amount }. Der Absender ist der von APIShared verifizierte Spieler (nie aus
// dem Paket); im Simulationsschritt auf allen Peers ausgeführt (Kirche.TestFill). Wirkt nur mit Kerzen.TestVorrat = true
// (Teil der Einigungs-ID, damit auf allen Peers gleich) und nur auf eigene, lebende Kapellen/Kirchen/Kathedralen.
// Die Route wird immer registriert (gleiche Routen auf allen Peers vor dem Mehrspielerstart).
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Networking;
using MessagePack;
using MessagePack.Formatters;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KircheChore
    {
        internal const string RouteName = "church-candles-fill";
        internal const ushort Protocol = 1;
        private static StableAuthenticatedChoreChannel<ChurchCandleFillPacket> _channel;
        internal static bool IsRegistered => _channel != null;

        /// <summary>Einmal auf dem Unity-Thread nach LibraryLoaded und APIShared-Bereitschaft, vor jeder Lobby.</summary>
        internal static void Register(ModApiClient api)
        {
            if (_channel != null) return;
            try
            {
                _channel = api.Network.RegisterStableAuthenticatedChore<ChurchCandleFillPacket>(RouteName, Protocol, Execute,
                    new AuthenticatedChoreChannelOptions<ChurchCandleFillPacket>
                    {
                        IsEnabled = () => Kirche.TestFillEnabled,
                        ValidatePayload = p => p != null && p.Protocol == Protocol && p.Amount >= 0 && p.Amount <= 250 && p.BuildingId > 0,
                        ValidateReceive = m => m.SenderPlayerId >= 1 && m.SenderPlayerId <= 8,
                        Diagnostic = d => Plugin.Log.LogWarning("Kirchen-Kerzen (Chore): " + d?.Reason),
                    });
                Plugin.Log.LogInfo($"Kirchen-Kerzen: Chore-Route '{RouteName}' v{Protocol} registriert (Test-Quelle, wirkt nur mit Kerzen.TestVorrat).");
            }
            catch (Exception e)
            {
                _channel = null;
                Plugin.Log.LogError("Kirchen-Kerzen: Chore-Route nicht registriert – Test-Füllung nicht möglich: " + e.Message);
            }
        }

        // Simulation, alle Peers, im selben Schritt. Keine Unity/Noesis-Zugriffe, kein Log.
        private static void Execute(AuthenticatedChoreMessage<ChurchCandleFillPacket> m) =>
            Kirche.TestFill(m.SenderPlayerId, m.Packet.BuildingId, m.Packet.GlobalId, m.Packet.Amount);

        internal static bool TryRequest(int buildingId, uint globalId, int amount, out string reason)
        {
            if (_channel == null) { reason = "Chore-Route nicht registriert."; return false; }
            if (!Kirche.TestFillEnabled) { reason = "Test-Füllung nicht aktiv (Kerzen.TestVorrat aus, Funktion inaktiv oder nicht zugelassen)."; return false; }
            if (amount < 0 || amount > 250) { reason = "Menge außerhalb 0..250."; return false; }
            NetworkSendResult r = _channel.Send(new ChurchCandleFillPacket { Protocol = Protocol, BuildingId = buildingId, GlobalId = globalId, Amount = amount });
            reason = r.Reason;
            return r.Submitted;
        }
    }

    /// <summary>Test/debug commands for church candles (stage A). Unity thread only; the effect follows when the synchronized
    /// Chore executes (normally within a few ticks), and the bonus/duration at the next game second.</summary>
    public static class ChurchCandleCommands
    {
        /// <summary>Requests "put <paramref name="amount"/> candles into church building X" (amount 1–250, capped at the
        /// size's capacity) or "empty it" (amount 0) for a chapel/church/cathedral of the local player. Only works with
        /// config Kerzen.TestVorrat = true. Returns whether the Chore was submitted locally (not that it executed).</summary>
        public static bool TryRequestTestFill(int buildingId, uint globalId, int amount, out string reason) =>
            KircheChore.TryRequest(buildingId, globalId, amount, out reason);
    }

    /// <summary>Wire packet of the "church-candles-fill" route (protocol 1). Do not change the layout without a new protocol.</summary>
    [MessagePackObject]
    [MessagePackFormatter(typeof(ChurchCandleFillPacketFormatter))]
    public sealed class ChurchCandleFillPacket
    {
        /// <summary>Always 1.</summary>
        [Key(0)] public int Protocol;
        /// <summary>One-based building ID.</summary>
        [Key(1)] public int BuildingId;
        /// <summary>GlobalId of the building (identity check on execution).</summary>
        [Key(2)] public uint GlobalId;
        /// <summary>Candles to add (1–250), or 0 = empty.</summary>
        [Key(3)] public int Amount;
    }

    /// <summary>Explicit formatter (APIShared requires one): array [Protocol, BuildingId, GlobalId, Amount].</summary>
    public sealed class ChurchCandleFillPacketFormatter : IMessagePackFormatter<ChurchCandleFillPacket>
    {
        /// <inheritdoc />
        public void Serialize(ref MessagePackWriter writer, ChurchCandleFillPacket value, MessagePackSerializerOptions options)
        {
            if (value == null) { writer.WriteNil(); return; }
            writer.WriteArrayHeader(4);
            writer.Write(value.Protocol);
            writer.Write(value.BuildingId);
            writer.Write(value.GlobalId);
            writer.Write(value.Amount);
        }

        /// <inheritdoc />
        public ChurchCandleFillPacket Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            if (reader.TryReadNil()) return null;
            int count = reader.ReadArrayHeader();
            var p = new ChurchCandleFillPacket();
            for (int i = 0; i < count; i++)
            {
                switch (i)
                {
                    case 0: p.Protocol = reader.ReadInt32(); break;
                    case 1: p.BuildingId = reader.ReadInt32(); break;
                    case 2: p.GlobalId = reader.ReadUInt32(); break;
                    case 3: p.Amount = reader.ReadInt32(); break;
                    default: reader.Skip(); break;
                }
            }
            return p;
        }
    }

    /// <summary>Read-only view of church candles (stage A). Thread-safe; the simulation publishes one immutable snapshot
    /// per game second. Nothing here changes the game state.</summary>
    public static class ChurchCandleDiagnostics
    {
        /// <summary>BuildingStates table (owner xcara.bienenstockde) and its save record.</summary>
        public const string TableId = Kirche.TableId, SaveRecordId = Kirche.SaveId;
        /// <summary>Vanilla blessing duration in native ticks (40 = 1 game second).</summary>
        public const int VanillaDurationTicks = KircheStubs.VanillaDuration;
        /// <summary>Patched sites (RVAs of CrusaderDE.dll FBCB9319…): blessing duration, blessed-percent store.</summary>
        public const int DurationSiteRva = KircheStubs.DurationSiteRva, CoverageSiteRva = KircheStubs.CoverageSiteRva;

        /// <summary>True when the native sites H1/H2 are installed (config Kerzen.Kirchen, verified DLL).</summary>
        public static bool IsPatched => Kirche.IsPatched;
        /// <summary>True when table, tick and lifecycle observer are registered as well.</summary>
        public static bool IsActive => Kirche.IsActive;
        /// <summary>True when admitted for the current mission (SimulationAgreement feature <see cref="FeatureId"/>).</summary>
        public static bool Admitted => Kirche.Admission.Active;
        /// <summary>SimulationAgreement feature ID (all values and the test switch).</summary>
        public static string FeatureId => Kirche.FeatureId;
        /// <summary>Config Kerzen.TestVorrat.</summary>
        public static bool TestFillConfigured => Kirche.TestFillConfigured;
        /// <summary>Test fills possible right now (configured, active, admitted).</summary>
        public static bool TestFillEnabled => Kirche.TestFillEnabled;
        /// <summary>True when the "church-candles-fill" Chore route is registered.</summary>
        public static bool TestFillRouteRegistered => KircheChore.IsRegistered;

        /// <summary>Settings per size (index 0 chapel, 1 church, 2 cathedral): duration percent, max coverage bonus (points),
        /// seconds per candle, capacity.</summary>
        public static int[] DurationPercent => (int[])Kirche.Settings.DurationPercent.Clone();
        /// <summary>See <see cref="DurationPercent"/>.</summary>
        public static int[] BonusPoints => (int[])Kirche.Settings.BonusPoints.Clone();
        /// <summary>See <see cref="DurationPercent"/>.</summary>
        public static int[] BurnSeconds => (int[])Kirche.Settings.BurnSeconds.Clone();
        /// <summary>See <see cref="DurationPercent"/>.</summary>
        public static int[] Capacity => (int[])Kirche.Settings.Capacity.Clone();

        /// <summary>Raw table values of a building identity (candle stock, burn progress seconds); -1 without table.</summary>
        public static int StockValue(int buildingId, uint globalId) => Kirche.StockOf(buildingId, globalId);
        /// <summary>See <see cref="StockValue"/>.</summary>
        public static int BurnValue(int buildingId, uint globalId) => Kirche.BurnOf(buildingId, globalId);

        // ---- Live values written by the native stubs (process counters; per-player values of the last statistics pass)
        /// <summary>Blessings written with the extended duration (H1) since game start.</summary>
        public static int ExtendedBlessings => Kirche.ReadField(KircheStubs.Extended, 0);
        /// <summary>Blessings written with vanilla 8000 (H1) since game start (all priests without candles, AI included).</summary>
        public static int VanillaBlessings => Kirche.ReadField(KircheStubs.Vanilla, 0);
        /// <summary>Statistics passes (H2) of players 1–8 since game start / passes with a bonus applied.</summary>
        public static int CoverageCalls => Kirche.ReadField(KircheStubs.Calls, 0);
        /// <summary>See <see cref="CoverageCalls"/>.</summary>
        public static int CoverageRaised => Kirche.ReadField(KircheStubs.Raised, 0);
        /// <summary>Player 1–8: blessed percent computed natively (before the bonus) in the last pass.</summary>
        public static int CoverageBefore(int player) => player < 1 || player > 8 ? -1 : Kirche.ReadField(KircheStubs.Raw, player);
        /// <summary>Player 1–8: value stored to +0x2240 by H2 in the last pass (after the bonus, max 100).</summary>
        public static int CoverageAfter(int player) => player < 1 || player > 8 ? -1 : Kirche.ReadField(KircheStubs.Final, player);
        /// <summary>Player 1–8: bonus points the stub currently adds (0 = vanilla).</summary>
        public static int CoverageBonus(int player) => player < 1 || player > 8 ? -1 : Kirche.ReadField(KircheStubs.Bonus, player);
        /// <summary>Player 1–8: live r_BlessedCiviliansPercent2 (+0x2240) that HUD, report and SE popularity read.</summary>
        public static int StoredPercent(int player) => Kirche.StoredPercent(player);
        /// <summary>Extended blessings per building ID since the mission/load started (H1).</summary>
        public static int ExtendedBlessingsOf(int buildingId) =>
            buildingId < 1 || buildingId > KircheStubs.MaxBuildingId ? 0 : Kirche.ReadField(KircheStubs.Blessed, buildingId);

        // ---- Managed counters (process)
        /// <summary>Candles burned since game start.</summary>
        public static long Consumed => Interlocked.Read(ref Kirche.Consumed);
        /// <summary>Test fills executed / rejected (Chore).</summary>
        public static long TestFills => Interlocked.Read(ref Kirche.TestFills);
        /// <summary>See <see cref="TestFills"/>.</summary>
        public static long TestFillsRejected => Interlocked.Read(ref Kirche.TestFillsRejected);
        /// <summary>Table rows cleared because their building is gone, deleted or its ID reused (0.7.1).</summary>
        public static long StaleRowsCleared => Interlocked.Read(ref Kirche.StaleCleared);
        /// <summary>Buildings that started or stopped burning.</summary>
        public static long LitTransitions => Interlocked.Read(ref Kirche.LitTransitions);

        /// <summary>Last snapshot (one game second), null before the first tick of a mission.</summary>
        public static Snapshot Current => Volatile.Read(ref _snapshot);
        private static Snapshot _snapshot;
        internal static void Publish(Snapshot s) => Volatile.Write(ref _snapshot, s);

        /// <summary>State at one game second.</summary>
        public sealed class Snapshot
        {
            internal Snapshot(int tick, IReadOnlyList<ChurchInfo> churches, IReadOnlyList<PlayerInfo> players)
            { Tick = tick; Churches = churches; Players = players; }
            /// <summary>Native map tick of the snapshot.</summary>
            public int Tick { get; }
            /// <summary>All living chapels/churches/cathedrals of players 1–8, ascending ID.</summary>
            public IReadOnlyList<ChurchInfo> Churches { get; }
            /// <summary>Players with church buildings or a bonus.</summary>
            public IReadOnlyList<PlayerInfo> Players { get; }
        }

        /// <summary>One church building.</summary>
        public sealed class ChurchInfo
        {
            internal ChurchInfo(int id, uint gid, int owner, int type, int stock, int progress, int capacity, bool priest, bool lit,
                int duration, long consumed, int extended, int presentWorkers, int workerId1)
            {
                BuildingId = id; GlobalId = gid; OwnerPlayerId = owner; BuildingType = type; Stock = stock; BurnProgressSeconds = progress;
                Capacity = capacity; PriestPresent = priest; Lit = lit; DurationTicks = duration; Consumed = consumed; ExtendedBlessings = extended; PresentWorkers = presentWorkers; WorkerId1 = workerId1;
            }
            /// <summary>One-based building ID.</summary>
            public int BuildingId { get; }
            /// <summary>Native GlobalId.</summary>
            public uint GlobalId { get; }
            /// <summary>Owner 1–8.</summary>
            public int OwnerPlayerId { get; }
            /// <summary>36 chapel, 37 church, 38 cathedral.</summary>
            public int BuildingType { get; }
            /// <summary>Candles in the building.</summary>
            public int Stock { get; }
            /// <summary>Seconds burned towards the next candle.</summary>
            public int BurnProgressSeconds { get; }
            /// <summary>Capacity of this size.</summary>
            public int Capacity { get; }
            /// <summary>Native field "workers present" (+0x1F6) as read in the tick.</summary>
            public int PresentWorkers { get; }
            /// <summary>Unit ID in worker slot 1 (+0x1FA), the priest; 0 = empty.</summary>
            public int WorkerId1 { get; }
            /// <summary>Priest present (0.7.2): +0x1F6 &gt; 0 and, if slot 1 is set, that unit is a living priest (health &gt; 0) of this building.</summary>
            public bool PriestPresent { get; }
            /// <summary>Stock &gt; 0 and priest present: bonus, longer duration and consumption apply.</summary>
            public bool Lit { get; }
            /// <summary>Blessing duration this building's priest writes (8000 when not lit).</summary>
            public int DurationTicks { get; }
            /// <summary>Candles burned since the mission/load started (this peer's process).</summary>
            public long Consumed { get; }
            /// <summary>Blessings with extended duration written by this building's priest since mission/load start.</summary>
            public int ExtendedBlessings { get; }
        }

        /// <summary>One player.</summary>
        public sealed class PlayerInfo
        {
            internal PlayerInfo(int player, int[] total, int[] lit, int bonus) { PlayerId = player; Total = total; LitCount = lit; Bonus = bonus; }
            /// <summary>Player 1–8.</summary>
            public int PlayerId { get; }
            /// <summary>Living buildings per size (chapel, church, cathedral).</summary>
            public IReadOnlyList<int> Total { get; }
            /// <summary>Burning buildings per size.</summary>
            public IReadOnlyList<int> LitCount { get; }
            /// <summary>Coverage bonus in percentage points given to the stub.</summary>
            public int Bonus { get; }
        }
    }
}
