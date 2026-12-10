// Bazaar (xCara Core): marked inn without innkeeper, hands out the luxury goods the chains register (candles, woollen goods …)
// to the citizens and gives popularity. Without registered goods it stays invisible (no button, no table).
//
// Every game second (SimulationTickEvents "bazaar-supply", under the engine monitor, every machine alike):
//   1. refill per bazaar and good up to Bazaar.StockMax from the owner's stockpile good; only above the good's reserve.
//   2. consumption: per bazaar and stocked good 1 piece every ConsumeSeconds (population > 0).
//   3. per player: coverage = bazaars with stock × CitizensPerBazaar / population; bonus = coverage·MaxCoverage/100 + sorts·PerSort.
// Bonus: SE PlayerR3EventHooks.OnPlayerCalculatePopularity (Pre) → Popularity += bonus × 25 (game unit; ale max 200).
// Stock and consumption progress in BuildingStates (table "bazaar", save entry "xCara.Core.Bazaar"), one slot per good. Slots
// follow the ids of the registered goods in ordinal order (candles, woollen_goods …), at most 5 bazaar goods.
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.Presentation;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Player;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace xCara.Core
{
    public static unsafe class Bazaar
    {
        public const int Slots = 5;   // BuildingStates allows 12 values: request, state, 5 × stock, 5 × progress
        public static readonly BuildingVariant V = new BuildingVariant(CorePlugin.Guid, "Bazaar", eStructs.STRUCT_INN, "bazaar", "xCara.Core.Bazaar", Extra());
        private static (string, int)[] Extra()
        {
            var e = new (string, int)[Slots * 2];
            for (int i = 0; i < Slots; i++) { e[i] = ("stock-" + i, 255); e[Slots + i] = ("consume-" + i, 255); }
            return e;
        }
        private static int ValueStock(int slot) => BuildingVariant.ValueBase + slot;
        private static int ValueProgress(int slot) => BuildingVariant.ValueBase + Slots + slot;

        // ---- Settings (read at start, part of the feature id)
        public static int StockMax = 20, CitizensPerBazaar = 60, ConsumeSeconds = 30, MaxCoverage = 4, PerSort = 1;
        private static CoreGood[] _goods = new CoreGood[0];   // slot order
        public static string FeatureId
        {
            get
            {
                var sb = new System.Text.StringBuilder($"bazaar-v2-m{StockMax}.b{CitizensPerBazaar}.c{ConsumeSeconds}.a{MaxCoverage}.s{PerSort}");
                foreach (CoreGood g in _goods) sb.Append('-').Append(g.Id).Append('.').Append(Reserve(g));
                return sb.ToString();
            }
        }

        private static readonly int[] _bonus = new int[9], _coverage = new int[9], _sorts = new int[9];
        private static int _lastSecond, _seenGeneration = int.MinValue;
        private static IDisposable _pop;
        public static long Refilled, Consumed, BonusApplied;
        public static volatile string State = "";

        public static int BonusPoints(int player) => player >= 1 && player <= 8 ? Volatile.Read(ref _bonus[player]) : 0;
        public static int CoveragePercent(int player) => player >= 1 && player <= 8 ? Volatile.Read(ref _coverage[player]) : 0;
        /// <summary>Goods in slot order (for the panel and the tests).</summary>
        public static CoreGood[] Goods => _goods;

        private static int Reserve(CoreGood g)
        {
            try { return g.BazaarReserve == null ? 0 : Math.Max(0, g.BazaarReserve()); } catch { return 0; }
        }

        /// <summary>Unity, after all chains are ready: start with the registered bazaar goods (none → stays off).</summary>
        internal static bool TryStart(ModApiClient api, out string reason)
        {
            var list = new List<CoreGood>();
            foreach (CoreGood g in CoreGoods.All) if (g.BazaarGood && g.Handle != null) list.Add(g);
            list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            if (list.Count == 0) { reason = "no chain registered a bazaar good."; return false; }
            if (list.Count > Slots) { CorePlugin.Log.LogWarning($"Bazaar: only the first {Slots} bazaar goods are used."); list.RemoveRange(Slots, list.Count - Slots); }
            _goods = list.ToArray();
            if (!V.TryStart(api, out reason)) return false;
            if (!SimulationTickEvents.TryRegister(CorePlugin.Guid, "bazaar-supply", OnTick, out reason, order: 30))
            { reason = "SimulationTickEvents not registered: " + reason; return false; }
            _pop = PlayerR3EventHooks.OnPlayerCalculatePopularity.Observable.Subscribe(OnPopularity);
            reason = string.Empty;
            return true;
        }

        private static void OnPopularity(PlayerCalculatePopularityEventArgs e)
        {
            if (e == null || e.Phase != EventHookPhase.Pre || !V.IsActive || !V.Admission.Active) return;
            int b = BonusPoints(e.PlayerId);
            if (b == 0) return;
            e.Popularity += b * 25;
            Interlocked.Increment(ref BonusApplied);
        }

        private static void OnTick(int tick)
        {
            if (!V.IsActive || !V.Admission.Active) return;
            int gen = V.Generation;
            if (gen != _seenGeneration)
            {
                _seenGeneration = gen;
                _lastSecond = tick;
                for (int p = 0; p <= 8; p++) { Volatile.Write(ref _bonus[p], 0); _coverage[p] = 0; _sorts[p] = 0; }
                return;
            }
            if (unchecked(tick - _lastSecond) < 40 && unchecked(tick - _lastSecond) >= 0) return;
            _lastSecond = tick;
            if (!CoreSim.InEngine) return;
            Second();
        }

        private static void Second()
        {
            BuildingStateTable table = V.Table;
            CoreGood[] goods = _goods;
            var withStock = new int[9];
            var sortMask = new int[9];
            var population = new int[9];
            for (int p = 1; p <= 8; p++) population[p] = Population(p);
            foreach (BuildingVariant.Tag t in V.Tags)
            {
                if (t.Owner < 1 || t.Owner > 8) continue;
                bool any = false;
                for (int g = 0; g < goods.Length; g++)
                {
                    CoreGood good = goods[g];
                    int stock = table.GetValue(t.Id, t.Gid, ValueStock(g));
                    if (good.IsActive)
                    {
                        int playerStock = Stock(good.Handle, t.Owner);
                        int want = BazaarLogic.Refill(stock, StockMax, playerStock, Reserve(good));
                        int got = want > 0 ? CoreSim.TakeFromPlayer(good.Handle, t.Owner, want) : 0;
                        if (got > 0 && table.TrySetFromSimulation(t.Id, t.Gid, ValueStock(g), (byte)Math.Min(255, stock + got))) { stock += got; Refilled += got; }
                    }
                    if (stock > 0 && population[t.Owner] > 0)
                    {
                        int prog = table.GetValue(t.Id, t.Gid, ValueProgress(g)) + 1;
                        if (prog >= ConsumeSeconds)
                        {
                            prog = 0;
                            stock--;
                            table.TrySetFromSimulation(t.Id, t.Gid, ValueStock(g), (byte)stock);
                            Consumed++;
                        }
                        table.TrySetFromSimulation(t.Id, t.Gid, ValueProgress(g), (byte)Math.Min(255, prog));
                    }
                    if (stock > 0) { any = true; sortMask[t.Owner] |= 1 << g; }
                }
                if (any) withStock[t.Owner]++;
            }
            var parts = new List<string>();
            for (int p = 1; p <= 8; p++)
            {
                int sorts = 0;
                for (int g = 0; g < goods.Length; g++) if ((sortMask[p] & (1 << g)) != 0) sorts++;
                int cov = BazaarLogic.Coverage(withStock[p], CitizensPerBazaar, population[p]);
                int bonus = BazaarLogic.BonusPoints(cov, sorts, MaxCoverage, PerSort);
                _coverage[p] = cov; _sorts[p] = sorts;
                Volatile.Write(ref _bonus[p], bonus);
                if (withStock[p] > 0 || bonus > 0) parts.Add($"P{p}: bazaars with stock {withStock[p]}, population {population[p]}, coverage {cov} %, sorts {sorts}, bonus +{bonus}");
            }
            string s = string.Join("; ", parts);
            if (s != State && s.Length > 0 && (State.Length == 0 || BonusChanged(s))) CorePlugin.Log.LogInfo("Bazaar: " + s);
            State = s;
        }

        private static bool BonusChanged(string s) => !string.Equals(Bonuses(s), Bonuses(State), StringComparison.Ordinal);
        private static string Bonuses(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string part in s.Split(';')) { int i = part.IndexOf("bonus", StringComparison.Ordinal); if (i >= 0) sb.Append(part.Substring(0, 3)).Append(part.Substring(i)); }
            return sb.ToString();
        }

        private static int Stock(NativeStockpileGood good, int player)
        {
            try { return good.TryGetStock(player, out GoodsBalance b, out _) ? b.Quantity : 0; } catch { return 0; }
        }

        private static int Population(int player)
        {
            return GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* r) && r != null ? (int)r->r_TotalPopulation : 0;
        }

        /// <summary>Stock of a good in a bazaar (tests, panel); -1 if the good is not a bazaar good.</summary>
        public static int StockIn(int id, uint gid, string goodId)
        {
            CoreGood[] goods = _goods;
            for (int g = 0; g < goods.Length; g++) if (goods[g].Id == goodId) return V.Table?.GetValue(id, gid, ValueStock(g)) ?? -1;
            return -1;
        }

        // ---- Panel (Unity)

        internal static string PanelLine1()
        {
            if (!BuildingPanelSections.TryGetContext(out BuildingPanelContext c) || c == null) return "";
            try
            {
                var sb = new System.Text.StringBuilder(Texts.Get("bazaar.stock")).Append(' ');   // the text loader trims the line end
                var notes = new List<string>();
                CoreGood[] goods = _goods;
                bool first = true;
                for (int g = 0; g < goods.Length; g++)
                {
                    if (!goods[g].IsActive) continue;
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append(goods[g].Label()).Append(' ').Append(V.Table.GetValue(c.BuildingId, c.GlobalId, ValueStock(g))).Append('/').Append(StockMax);
                    int r = Reserve(goods[g]);
                    if (r > 0) notes.Add(Texts.Format("bazaar.reserve", goods[g].Label(), r + 1));
                }
                if (notes.Count > 0) sb.Append(" (").Append(string.Join("; ", notes)).Append(").");
                return sb.ToString();
            }
            catch { return Texts.Get("bazaar.line1.fallback"); }
        }

        internal static string PanelLine2()
        {
            if (!BuildingPanelSections.TryGetContext(out BuildingPanelContext c) || c == null) return "";
            int p = c.OwnerPlayerId;
            return Texts.Format("bazaar.line2", CoveragePercent(p), BonusPoints(p), CitizensPerBazaar, PerSort);
        }
    }
}
