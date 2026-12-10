// Simulation side of xCara Core: stockpile sectors of the own goods, stocks, markets, AI sale and goods exchange helpers.
//
// Tick (SimulationTickEvents "core-goods", every game second, under the engine monitor, every machine alike):
//   - scan: stockpile sectors (goods yard, alive, ascending id) and markets (trade post) per player;
//   - sectors: which own good claims a sector (APIShared IsClaimedBy) and how many pieces lie there → published table for the
//     stack art and the stockpile panel (Unity reads it without a lock, a new array per refresh);
//   - stocks per good and player (TryGetStock) → published for market and panel;
//   - AI sale of goods with AiSellByCore: AI players with a market sell everything above their AIC limit trade_resources_at once
//     the surplus exceeds trade_minimum (like the native sale rule), every AI.SellSeconds.
// Helpers for the chains and the bazaar: InEngine, TakeFromPlayer, Deposit (sector near a tile, then player exchange).
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.Multiplayer;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace xCara.Core
{
    public static unsafe class CoreSim
    {
        private static object _engine;
        private static NativeStorageClient _storage;
        private static volatile bool _started;
        public static bool IsStarted => _started;

        // Settings (Core config, read at start)
        public static bool AiSell = true;
        public static int AiSellSeconds = 20;

        /// <summary>Unity, after APIShared is ready.</summary>
        internal static bool TryStart(ModApiClient api, out string reason)
        {
            if (!api.TryGetNativeWorldReads(out NativeWorldReadClient reads, out NativeCapabilityDiagnostic d))
            { reason = $"engine monitor not available ({d?.State}): {d?.Reason}"; return false; }
            _engine = reads.SyncRoot;
            _storage = api.NativeStorage;
            if (!SimulationTickEvents.TryRegister(CorePlugin.Guid, "core-goods", OnTick, out reason, order: 6))
            { reason = "SimulationTickEvents not registered: " + reason; return false; }
            // AI sale in its own late tick (order 36 like the weaver before): in the early tick TryGetStock read the wool too early
            // (run kischaf8 of BienenstockDE).
            if (!SimulationTickEvents.TryRegister(CorePlugin.Guid, "core-ai-sale", OnSaleTick, out reason, order: 36))
            { reason = "SimulationTickEvents (AI sale) not registered: " + reason; return false; }
            _started = true;
            reason = string.Empty;
            return true;
        }

        /// <summary>In the simulation tick under the engine monitor?</summary>
        public static bool InEngine => _engine != null && Monitor.IsEntered(_engine);

        public static bool IsAi(int player)
        {
            try { return GamePlayerManagerAPI.Instance.IsAIPlayer(player); } catch { return true; }
        }

        // ================================================================ Tick

        private static int _lastSecond, _seconds;
        private static readonly bool[] HasMarket = new bool[9];
        public static bool MarketOf(int p) => p >= 1 && p <= 8 && Volatile.Read(ref _markets)[p];
        private static bool[] _markets = new bool[9];
        public static long Ticks, Scans;

        private struct Sector { public int Id, Owner, X, Y; public uint Gid; }
        private static readonly List<Sector> Sectors = new List<Sector>();

        private static void OnTick(int tick)
        {
            if (!_started || !InEngine) return;
            if (unchecked(tick - _lastSecond) < 40 && unchecked(tick - _lastSecond) >= 0) return;
            _lastSecond = tick;
            _seconds++;
            Ticks++;
            CoreGood[] goods = CoreGoods.All;
            bool any = false;
            foreach (CoreGood g in goods) if (g.IsActive) { any = true; break; }
            if (!any) { if (_claims.Length != 1) Publish(new byte[1], new int[1], new int[1], new int[9 * (CoreGoods.MaxGoods + 1)]); return; }
            Scan();
            Refresh(goods);
        }

        private static int _saleLast, _saleSeconds;
        private static void OnSaleTick(int tick)
        {
            if (!_started || !AiSell || !InEngine) return;
            if (unchecked(tick - _saleLast) < 40 && unchecked(tick - _saleLast) >= 0) return;
            _saleLast = tick;
            _saleSeconds++;
            if (_saleSeconds % Math.Max(1, AiSellSeconds) != 0) return;
            SellForAi(CoreGoods.All);
        }

        private static void Scan()
        {
            Scans++;
            Sectors.Clear();
            for (int p = 0; p < HasMarket.Length; p++) HasMarket[p] = false;
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            fixed (GameBuilding* first = buildings)
            {
                for (int index = 0; index < buildings.Length; index++)
                {
                    GameBuilding* b = first + index;
                    if (b->r_GlobalId == 0 || b->r_AliveState != AliveState.IsAlive) continue;
                    int owner = b->r_PlayerIdOwner;
                    if (owner < 1 || owner > 8) continue;
                    if (b->r_BuildingType == eStructs.STRUCT_GOODS_YARD)
                        Sectors.Add(new Sector { Id = index + 1, Owner = owner, X = b->r_TilePositionXBegin, Y = b->r_TilePositionYBegin, Gid = b->r_GlobalId });
                    else if (b->r_BuildingType == eStructs.STRUCT_TRADEPOST) HasMarket[owner] = true;
                }
            }
            Volatile.Write(ref _markets, (bool[])HasMarket.Clone());
        }

        // ---- Published tables (Unity reads without lock)
        private static byte[] _claims = new byte[1];          // sector id → good index (0 = none)
        private static int[] _origins = new int[1];            // sector id → x | y << 16
        private static int[] _quantities = new int[1];         // sector id → pieces of the claiming good
        private static int[] _stocks = new int[9 * (CoreGoods.MaxGoods + 1)];   // [good index * 9 + player], -1 unknown

        private static void Refresh(CoreGood[] goods)
        {
            int max = 0;
            foreach (Sector s in Sectors) if (s.Id > max) max = s.Id;
            var claims = new byte[max + 1];
            var origins = new int[max + 1];
            var quantities = new int[max + 1];
            foreach (Sector s in Sectors)
            {
                if (_storage == null || !_storage.TryObserveStockpileSector(s.Id, out NativeStockpileSector o, out _) || o.GlobalId != s.Gid) continue;
                origins[s.Id] = (s.X & 0xFFFF) | (s.Y << 16);
                foreach (CoreGood g in goods)
                {
                    if (g.Handle == null || !o.IsClaimedBy(g.Handle)) continue;
                    claims[s.Id] = (byte)g.Index;
                    quantities[s.Id] = Math.Max(0, o.ClaimedQuantity);
                    break;
                }
            }
            var stocks = new int[9 * (CoreGoods.MaxGoods + 1)];
            for (int i = 0; i < stocks.Length; i++) stocks[i] = -1;
            foreach (CoreGood g in goods)
            {
                if (g.Handle == null) continue;
                for (int p = 1; p <= 8; p++)
                {
                    try { stocks[g.Index * 9 + p] = g.Handle.TryGetStock(p, out GoodsBalance b, out _) ? b.Quantity : 0; }
                    catch { stocks[g.Index * 9 + p] = -1; }
                }
            }
            Publish(claims, origins, quantities, stocks);
        }

        private static void Publish(byte[] claims, int[] origins, int[] quantities, int[] stocks)
        {
            Volatile.Write(ref _origins, origins);
            Volatile.Write(ref _quantities, quantities);
            Volatile.Write(ref _stocks, stocks);
            Volatile.Write(ref _claims, claims);
        }

        /// <summary>Good index claiming the sector (building id), 0 = none. State of the last refresh (every game second).</summary>
        public static int SectorClaim(int id)
        {
            byte[] c = Volatile.Read(ref _claims);
            return id >= 1 && id < c.Length ? c[id] : 0;
        }

        public static int SectorQuantity(int id)
        {
            int[] q = Volatile.Read(ref _quantities);
            return id >= 1 && id < q.Length ? q[id] : 0;
        }

        public static int[] ClaimedSectors()
        {
            byte[] c = Volatile.Read(ref _claims);
            var list = new List<int>();
            for (int i = 1; i < c.Length; i++) if (c[i] != 0) list.Add(i);
            return list.ToArray();
        }

        public static bool TrySectorOrigin(int id, out int x, out int y)
        {
            int[] o = Volatile.Read(ref _origins);
            x = y = 0;
            if (id < 1 || id >= o.Length || o[id] == 0) return false;
            x = o[id] & 0xFFFF; y = o[id] >> 16;
            return true;
        }

        /// <summary>Stock of a good for a player (last refresh), -1 unknown.</summary>
        public static int StockOf(CoreGood g, int player)
        {
            if (g == null || player < 1 || player > 8) return -1;
            int[] s = Volatile.Read(ref _stocks);
            int i = g.Index * 9 + player;
            return i >= 0 && i < s.Length ? s[i] : -1;
        }

        // ================================================================ AI sale (like the native rule FUN_18003ee10)

        private const int AicIdRva = 0x379D0D0, PlayerStride = 0x583C, AicArrayRva = 0x404C950, AicStride = 0x5E4;
        private const int AicTradeResourcesAt = 0xB0, AicTradeMinimum = 0xC4;
        public static long AiSold, AiGold, AiSales, AiFailed;
        private static readonly int[] SalesLogged = new int[9];

        /// <summary>AIC limit (trade_resources_at) and minimum surplus (trade_minimum) of the player; false without AI lord.</summary>
        public static bool AicLimits(int player, out int limit, out int minimum)
        {
            limit = minimum = 0;
            long image = NativePatches.Module.ToInt64();
            if (image == 0 || !NativePatches.ImageVerified || player < 1 || player > 8) return false;
            int aic = *(int*)(image + AicIdRva + (long)player * PlayerStride);
            if (aic < 1 || aic > 64) return false;
            byte* rec = (byte*)(image + AicArrayRva + (long)(aic - 1) * AicStride);
            limit = Math.Max(0, *(int*)(rec + AicTradeResourcesAt));
            minimum = Math.Max(0, *(int*)(rec + AicTradeMinimum));
            return true;
        }

        private static void SellForAi(CoreGood[] goods)
        {
            for (int p = 1; p <= 8; p++)
            {
                if (!MarketOf(p) || !IsAi(p) || !AicLimits(p, out int limit, out int minimum)) continue;
                foreach (CoreGood g in goods)
                {
                    if (!g.AiSellByCore || !g.IsActive) continue;
                    int have = 0;
                    try { if (g.Handle.TryGetStock(p, out GoodsBalance b, out _)) have = b.Quantity; } catch { }
                    if (have <= limit + minimum) continue;
                    int sold = SellPlayer(g.Handle, p, have - limit, g.SellPrice, out int gold);
                    if (sold <= 0) { AiFailed++; continue; }
                    AiSold += sold; AiGold += gold; AiSales++;
                    if (SalesLogged[p]++ < 5)
                        CorePlugin.Log.LogInfo($"AI player {p} sells {sold} {g.Id} for {gold} gold (stock {have}, AIC limit {limit}+{minimum}).");
                }
            }
        }

        /// <summary>Sell up to qty pieces of the player's good: all at once, otherwise piece by piece; gold = pieces × price / 5.</summary>
        public static int SellPlayer(NativeStockpileGood good, int player, int qty, int pricePer5, out int gold)
        {
            gold = 0;
            if (good == null || qty <= 0) return 0;
            int all = qty * pricePer5 / 5;
            if (good.TryGetLastSequence(out long last, out _) && last != long.MaxValue &&
                good.TryExchangePlayer(player, last + 1, -qty, all, out GoodsTransactionStatus st, out _) && st == GoodsTransactionStatus.Applied)
            { gold = all; return qty; }
            int sold = 0;
            for (int i = 0; i < qty; i++)
            {
                int g = (sold + 1) * pricePer5 / 5 - sold * pricePer5 / 5;
                if (!good.TryGetLastSequence(out last, out _) || last == long.MaxValue) break;
                if (!good.TryExchangePlayer(player, last + 1, -1, g, out st, out _) || st != GoodsTransactionStatus.Applied) break;
                sold++; gold += g;
            }
            return sold;
        }

        // ================================================================ Exchange helpers (only in the tick under the engine monitor)

        public static long ExchangeFailures;
        public static string LastFailure = "";
        private static bool _warnedFault;

        /// <summary>Take pieces of a good from the player (all at once, else one by one). Returns taken.</summary>
        public static int TakeFromPlayer(NativeStockpileGood good, int player, int n)
        {
            if (good == null || n <= 0 || !InEngine) return 0;
            if (ExchangePlayer(good, player, -n)) return n;
            int got = 0;
            while (got < n && ExchangePlayer(good, player, -1)) got++;
            return got;
        }

        /// <summary>The stockpile sector a deposit of n pieces near (x, y) would go to (nothing is booked): its building id and tile.
        /// False when no sector takes them (stockpile full or none). Simulation, under the engine monitor.</summary>
        public static bool FindDepositSector(NativeStockpileGood good, int player, int n, int x, int y, out int sectorId, out int sx, out int sy, out string why)
        {
            sectorId = sx = sy = 0;
            why = "";
            if (good == null) { why = "no stockpile good"; return false; }
            if (!InEngine) { why = "not under the engine monitor"; return false; }
            if (!good.TryFindDepositSector(player, n, x, y, out NativeStockpileSector sector, out why) || sector.PlayerId != player) return false;
            sectorId = sector.BuildingId; sx = sector.TileX; sy = sector.TileY;
            return true;
        }

        /// <summary>Store pieces of a good: the deposit sector nearest to (x, y), else the player exchange. Returns stored.</summary>
        public static int Deposit(NativeStockpileGood good, int player, int n, int x, int y, out string why)
        {
            why = "";
            if (good == null) { why = "no stockpile good"; return 0; }
            if (!InEngine) { why = "not under the engine monitor"; return 0; }
            if (!good.TryGetLastSequence(out long last, out why) || last == long.MaxValue) { why = "sequence: " + why; return 0; }
            GoodsTransactionStatus st = GoodsTransactionStatus.Applied;
            if (good.TryFindDepositSector(player, n, x, y, out NativeStockpileSector sector, out why) && sector.PlayerId == player &&
                good.TryExchange(sector, last + 1, n, 0, out st, out why) && st == GoodsTransactionStatus.Applied) return n;
            if (!good.TryGetLastSequence(out last, out why)) { why = "sequence: " + why; return 0; }
            if (good.TryExchangePlayer(player, last + 1, n, 0, out st, out why) && st == GoodsTransactionStatus.Applied) return n;
            why = $"{st} {why}";
            return 0;
        }

        private static bool ExchangePlayer(NativeStockpileGood good, int player, int delta)
        {
            if (player < 1 || player > 8 || delta == 0) return false;
            if (!good.TryGetLastSequence(out long last, out string reason) || last == long.MaxValue) { Fail("sequence: " + reason); return false; }
            if (good.TryExchangePlayer(player, last + 1, delta, 0, out GoodsTransactionStatus status, out reason) && status == GoodsTransactionStatus.Applied) return true;
            if (status != GoodsTransactionStatus.CapacityExceeded && status != GoodsTransactionStatus.InsufficientStock && status != GoodsTransactionStatus.LimitReached)
                Fail($"player {player}: {status} {reason}");
            return false;
        }

        private static void Fail(string text)
        {
            ExchangeFailures++;
            LastFailure = text;
            try { SimulationAgreement.ReportFault("xCara Core goods: " + text); } catch { /* never throw into the simulation */ }
            if (!_warnedFault) { _warnedFault = true; CorePlugin.Log.LogWarning("Goods: " + text + " (reported once)."); }
        }
    }
}
