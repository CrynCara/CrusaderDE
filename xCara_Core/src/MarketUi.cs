// Own goods in the market (xCara Core): buy and sell the registered stockpile goods in the resources tab.
//
// UI: the XAML patch adds six collapsed slots to the resources tab of the market (TradingResourcesPanel): button, count and
// label xCaraTradeGood0..5 (no Command). Core fills one slot per registered good (symbol, label), hides the rest and, while
// the row is visible, moves the four Vanilla goods left (the ?-button would cover our goods otherwise). A click opens the normal
// trade window (sub mode 57) with wood as anchor and takes it over at once via APIShared MarketSelections (TryBegin). While the
// selection is active, the GUI check (post, after FatControler) paints image, stock, amounts and prices of our good and binds
// buy/sell to own commands (lease.TrySubmit) – the Vanilla trade of the anchor is never triggered. Prev/next arrows are hidden
// meanwhile. When the selection ends (back, other building) the Vanilla commands are restored.
// Trade: the TrySubmit callback queues an order; it is booked in the simulation tick under the engine monitor
// (NativeStockpileGood.TryExchangePlayer: good ± amount, gold ∓ price, all or nothing). Stockpile goods exist only in single
// player / editor, so there is no multiplayer path.
// Prices per 5 pieces: sell = the good's sell price, buy = sell × Market.BuyFactor.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.Presentation;
using APIShared.Simulation;
using CrusaderDE;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;

namespace xCara.Core
{
    public static class MarketUi
    {
        public const int Amount = 5, AnchorWood = 2, TradeSubMode = 57, Slots = CoreGoods.MaxGoods;
        public static int BuyFactor = 2;
        public const string RowName = "xCaraTradeGoods";

        private sealed class Slot
        {
            internal CoreGood Good;
            internal Button Button;
            internal TextBlock Count, Label;
            internal FrameworkElement[] Parts;
            internal bool Used;
        }

        private static readonly Dictionary<string, MarketSelectionRegistration> Regs = new Dictionary<string, MarketSelectionRegistration>(StringComparer.Ordinal);
        private static readonly Slot[] SlotList = new Slot[Slots];

        private struct Order { public CoreGood G; public int Player; public int Delta; public int Gold; }
        private static readonly ConcurrentQueue<Order> Orders = new ConcurrentQueue<Order>();

        // ---- Diagnosis (Unity writes, everyone reads)
        public static volatile bool Registered, Found, PanelShown;
        public static volatile string Active = "", LastResult = "";
        public static long Bought, Sold, GoldIn, GoldOut, Refused;
        public static volatile int ShownGoods;

        private static HUD_Buildings _hud;
        private static FrameworkElement _goodsRow;
        private static CoreGood _cur;
        private static MarketSelectionLease _lease;
        private static Button _buy, _sell, _prev, _next;
        private static Image _prevImg, _nextImg;
        private static System.Windows.Input.ICommand _origBuySell;
        private static bool _reportedMissing;
        private static string _uiError;   // simulation → Unity: refused trade, shown once in the trade window

        /// <summary>Unity, after all chains are ready: one selection per good, GUI check observer and simulation tick.</summary>
        internal static void Register()
        {
            foreach (CoreGood g in CoreGoods.All)
            {
                if (g.Handle == null) continue;
                CoreGood good = g;
                if (!MarketSelections.TryRegister(CorePlugin.Guid, "market-" + g.Id, t => Submit(good, t), out MarketSelectionRegistration reg, out string why))
                { CorePlugin.Log.LogWarning($"Market: {g.Id} not registered: {why}"); continue; }
                Regs[g.Id] = reg;
            }
            if (Regs.Count == 0) { CorePlugin.Log.LogInfo("Market: no own goods registered – market tab stays Vanilla."); return; }
            if (!PresentationEvents.TryRegister(PresentationOperation.GuiChecks, CorePlugin.Guid, "market-goods", null, OnGuiChecks, out string reason))
            { CorePlugin.Log.LogWarning("Market: GUI checks not available: " + reason); return; }
            if (!SimulationTickEvents.TryRegister(CorePlugin.Guid, "market-goods-trade", OnTick, out reason, order: 40))
            { CorePlugin.Log.LogWarning("Market: simulation tick not registered: " + reason); return; }
            Registered = true;
            CorePlugin.Log.LogInfo($"Market: {string.Join(", ", new List<string>(Regs.Keys).ToArray())} in the resources tab (buy = sell × {BuyFactor}, {Amount} pieces each).");
        }

        private static int Me() { int p = PlayerPerspectiveAPI.GetControlledPlayerId(); return p >= 1 && p <= 8 ? p : 0; }
        private static int BuyPrice(CoreGood g) => g.SellPrice * Math.Max(1, BuyFactor);

        // ================================================================ Unity

        private static void OnGuiChecks(PresentationPostEventArgs args)
        {
            try
            {
                if (!args.OriginalCompleted) return;
                MainViewModel vm = MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
                HUD_Buildings hud = vm?.HUDBuildingPanel;
                if (hud == null) return;
                if (!ReferenceEquals(hud, _hud)) Bind(hud);
                if (_goodsRow == null) return;
                int shown = Me() > 0 ? Fill() : 0;
                bool on = shown > 0;
                Visibility v = on ? Visibility.Visible : Visibility.Collapsed;
                if (_goodsRow.Visibility != v || shown != ShownGoods) { _goodsRow.Visibility = v; Shift(on ? Offset(shown) : 0f); }
                ShownGoods = shown;
                PanelShown = on;
                if (on)
                    foreach (Slot s in SlotList)
                    {
                        if (s?.Good == null) continue;
                        int st = CoreSim.StockOf(s.Good, Me());
                        string t = st < 0 ? "–" : st.ToString();
                        if (s.Count.Text != t) s.Count.Text = t;
                    }

                string err = Interlocked.Exchange(ref _uiError, null);
                if (err != null && _lease != null) Error(err);
                if (_lease == null) return;
                MarketSelectionStatus status = _lease.GetStatus(out MarketSelectionContext ctx);
                if (status == MarketSelectionStatus.Closed || !on || _cur == null || !_cur.IsActive) { End("selection ended"); return; }
                Paint(vm, status == MarketSelectionStatus.Active);
            }
            catch (Exception e)
            {
                if (!_reportedMissing) CorePlugin.Log.LogWarning("Market: " + e.Message);
                _reportedMissing = true;
            }
        }

        /// <summary>Put the active goods into the slots (declaration order); returns their number.</summary>
        private static int Fill()
        {
            int n = 0;
            foreach (CoreGood g in CoreGoods.All)
            {
                if (!g.IsActive || !Regs.ContainsKey(g.Id) || n >= Slots || SlotList[n] == null) continue;
                Slot s = SlotList[n++];
                if (!ReferenceEquals(s.Good, g))
                {
                    s.Good = g;
                    s.Label.Text = g.Label();
                    s.Button.Tag = g.Label();   // hover tooltip (XAML Tag is a placeholder)
                    if (g.SymbolFile == null || !UiImages.Apply(s.Button, g.SymbolFile)) { /* XAML placeholder stays */ }
                }
                foreach (FrameworkElement f in s.Parts) if (f.Visibility != Visibility.Visible) f.Visibility = Visibility.Visible;
                if (!s.Used) { s.Used = true; s.Button.IsHitTestVisible = true; ShownGoods = -1; }
            }
            for (int i = n; i < Slots; i++)
            {
                Slot s = SlotList[i];
                if (s == null) continue;
                s.Good = null;
                foreach (FrameworkElement f in s.Parts) if (f.Visibility != Visibility.Collapsed) f.Visibility = Visibility.Collapsed;
                // The BTN_Building style owns Visibility/Opacity of the button (storyboards) → move unused buttons out of sight.
                if (s.Used || s.Button.RenderTransform == null) { s.Used = false; s.Button.IsHitTestVisible = false; s.Button.RenderTransform = new TranslateTransform(-10000f, 0f); }
            }
            return n;
        }

        // Right of pitch there is room for one good (the ?-button covers the rest) → the four Vanilla goods move left (optically
        // only) while our row is visible: 100 for up to three goods, 62 more for each further one.
        public static float Offset(int goods) => goods <= 0 ? 0f : -100f - 62f * Math.Max(0, goods - 3);
        private static readonly List<UIElement> _vanillaGoods = new List<UIElement>();

        private static void Shift(float dx)
        {
            foreach (UIElement e in _vanillaGoods) e.RenderTransform = dx == 0f ? null : new TranslateTransform(dx, 0f);
            float own = Math.Min(0f, dx + 100f);   // with more than three goods our slots start further left as well
            foreach (Slot s in SlotList)
            {
                if (s == null) continue;
                foreach (FrameworkElement f in s.Parts)
                    f.RenderTransform = !s.Used && ReferenceEquals(f, s.Button) ? new TranslateTransform(-10000f, 0f) : own == 0f ? null : new TranslateTransform(own, 0f);
            }
        }

        private static void CollectVanillaGoods(HUD_Buildings hud)
        {
            _vanillaGoods.Clear();
            if (!(hud.FindName("TradingResourcesPanel") is Panel panel)) return;
            foreach (UIElement c in panel.Children)
            {
                if (ReferenceEquals(c, _goodsRow) || !(c is FrameworkElement f) || f.VerticalAlignment != VerticalAlignment.Bottom) continue;
                float b = f.Margin.Bottom;
                bool good = c is Button btn ? (btn.Name == "TradeWood" || btn.Name == "TradeStone" || btn.Name == "TradeIron" || btn.Name == "TradePitch")
                                            : (b == 20f || b == 82f) && (c is TextBlock || c is Image);
                if (good) _vanillaGoods.Add(c);
            }
        }

        private static void Bind(HUD_Buildings hud)
        {
            if (_lease != null) End("new HUD");
            foreach (Slot s in SlotList) if (s?.Button != null) s.Button.Click -= OnClick;
            _hud = hud; _goodsRow = null; Found = false;
            _goodsRow = hud.FindName(RowName) as FrameworkElement;
            _buy = hud.FindName("TradeBuy") as Button; _sell = hud.FindName("TradeSell") as Button;
            _prev = hud.FindName("TradePrevGood") as Button; _next = hud.FindName("TradeNextGood") as Button;
            _prevImg = hud.FindName("TradePrevGoodsImage") as Image; _nextImg = hud.FindName("TradeNextGoodsImage") as Image;
            bool ok = _goodsRow != null && _buy != null && _sell != null;
            for (int i = 0; i < Slots; i++)
            {
                var s = new Slot
                {
                    Button = hud.FindName("xCaraTradeGood" + i) as Button,
                    Count = hud.FindName("xCaraTradeGood" + i + "Count") as TextBlock,
                    Label = hud.FindName("xCaraTradeGood" + i + "Label") as TextBlock,
                };
                if (s.Button == null || s.Count == null || s.Label == null) { ok = false; break; }
                s.Parts = new FrameworkElement[] { s.Button, s.Count, s.Label };
                SlotList[i] = s;
            }
            if (!ok)
            {
                _goodsRow = null;
                for (int i = 0; i < Slots; i++) SlotList[i] = null;
                if (!_reportedMissing) CorePlugin.Log.LogWarning("Market: buttons not found in the HUD – XAML patch (HUD_Buildings.xaml) applied?");
                _reportedMissing = true;
                return;
            }
            foreach (Slot s in SlotList) s.Button.Click += OnClick;
            CollectVanillaGoods(hud);
            ShownGoods = -1;
            Found = true;
            CorePlugin.Log.LogInfo($"Market: {Slots} goods slots wired ({_vanillaGoods.Count} Vanilla elements move while our row is shown).");
        }

        private static void OnClick(object sender, RoutedEventArgs e)
        {
            try
            {
                Slot s = Array.Find(SlotList, x => x != null && ReferenceEquals(x.Button, sender));
                MainViewModel vm = MainViewModel.Instance;
                if (s?.Good == null || vm == null || !s.Good.IsActive || !Regs.TryGetValue(s.Good.Id, out MarketSelectionRegistration reg)) return;
                if (_lease != null) End("new good");
                vm.ButtonNewTradeGoodsTypeCommand.Execute(AnchorWood.ToString());   // normal trade window, anchor wood
                if (!reg.TryBegin(vm, AnchorWood, out MarketSelectionLease lease))
                { CorePlugin.Log.LogWarning($"Market: {s.Good.Id} – trade window not taken over."); return; }
                _cur = s.Good; _lease = lease; Active = s.Good.Id;
                // Bind own commands at once (also while Pending); enabled only once the selection reports Active.
                _origBuySell = vm.ButtonBuySellCommand;
                _buy.Command = new DelegateCommand(_ => Trade(lease, MarketPriceDirection.Buy));
                _sell.Command = new DelegateCommand(_ => Trade(lease, MarketPriceDirection.Sell));
                _buy.IsEnabled = _sell.IsEnabled = false;
                Paint(vm, false);
            }
            catch (Exception ex) { CorePlugin.Log.LogError("Market: click failed: " + ex); }
        }

        private static void Trade(MarketSelectionLease lease, MarketPriceDirection dir)
        {
            if (!lease.TrySubmit(dir, Amount)) { Interlocked.Increment(ref Refused); Error(Texts.Get("market.notpossible")); }
        }

        private static void Paint(MainViewModel vm, bool active)
        {
            CoreGood g = _cur;
            if (g == null) return;
            int me = Me(), stock = CoreSim.StockOf(g, me), sell = g.SellPrice, buy = BuyPrice(g);
            int gold = me > 0 ? GamePlayerManagerAPI.Instance.GetGoodAmount(me, eGoods.STORED_GOLD) : 0;
            var sprite = vm.goodsSpriteEnumFromGoodsEnum((Enums.Goods)(g.LookGood > 0 ? g.LookGood : 4));
            var own = g.SymbolFile == null ? null : UiImages.Load(g.SymbolFile);
            vm.TradeGoodsImage = own ?? vm.GameSprites[(int)sprite];
            vm.SetSpriteWidth1((int)sprite, 100);
            vm.TradeGoodsAmountText = stock < 0 ? "–" : stock.ToString();
            vm.BuyText = Translate.Instance.lookUpText("TEXT_IN_TRADEPOST_006") + " " + Amount;
            vm.SellText = Translate.Instance.lookUpText("TEXT_IN_TRADEPOST_007") + " " + Amount;
            vm.BuyPriceText = buy.ToString();
            vm.SellPriceText = sell.ToString();
            _buy.IsEnabled = active && gold >= buy;
            _sell.IsEnabled = active && stock >= 1;
            foreach (UIElement e in new UIElement[] { _prev, _next, _prevImg, _nextImg }) if (e != null && e.Visibility != Visibility.Hidden) e.Visibility = Visibility.Hidden;
        }

        private static void End(string why)
        {
            try { _lease?.Close(); } catch { }
            _lease = null; _cur = null; Active = "";
            if (_origBuySell != null) { if (_buy != null) _buy.Command = _origBuySell; if (_sell != null) _sell.Command = _origBuySell; }
            foreach (UIElement e in new UIElement[] { _prev, _next, _prevImg, _nextImg }) if (e != null) e.Visibility = Visibility.Visible;
        }

        private static void Error(string text)
        {
            LastResult = text;
            try
            {
                MainViewModel vm = MainViewModel.Instance;
                vm.TradeErrorText = text;
                vm.HUDBuildingPanel?.RefTradeErrorAnination?.Seek(TimeSpan.Zero);
                vm.HUDBuildingPanel?.RefTradeErrorAnination?.Begin();
            }
            catch { }
        }

        // MarketSelections callback (Unity, after a fresh identity check): accept the order, book it in the tick.
        private static bool Submit(CoreGood g, MarketSelectionTrade t)
        {
            int p = t.Context.PlayerId;
            if (p < 1 || p > 8 || t.Quantity <= 0 || !g.IsActive) return false;
            bool buy = t.Direction == MarketPriceDirection.Buy;
            int price = buy ? BuyPrice(g) : g.SellPrice;
            int gold = t.Quantity * price / Amount;
            Orders.Enqueue(new Order { G = g, Player = p, Delta = buy ? t.Quantity : -t.Quantity, Gold = buy ? -gold : gold });
            return true;
        }

        // ================================================================ Simulation

        private static void Refuse(string text) { LastResult = text; Interlocked.Increment(ref Refused); Volatile.Write(ref _uiError, text); }

        private static void OnTick(int tick)
        {
            while (Orders.TryDequeue(out Order a))
            {
                NativeStockpileGood g = a.G.Handle;
                if (g == null) continue;
                int qty = a.Delta, gold = a.Gold;
                if (qty < 0)
                {
                    // sale: at most the stock (like Vanilla with rests below 5)
                    int have = g.TryGetStock(a.Player, out GoodsBalance b, out _) ? b.Quantity : 0;
                    if (have <= 0) { Refuse(Texts.Format("market.nothing", a.G.Label())); continue; }
                    if (-qty > have) { gold = gold * have / -qty; qty = -have; }
                }
                else if (GamePlayerManagerAPI.Instance.GetGoodAmount(a.Player, eGoods.STORED_GOLD) < -gold)
                { Refuse(Texts.Get("market.nogold")); continue; }
                if (!g.TryGetLastSequence(out long last, out string why) || last == long.MaxValue) { LastResult = "sequence: " + why; continue; }
                bool ok = g.TryExchangePlayer(a.Player, last + 1, qty, gold, out GoodsTransactionStatus st, out why) && st == GoodsTransactionStatus.Applied;
                // Buying a good without a started sector → CapacityExceeded although empty sectors exist (BienenstockDE runs markt3/4):
                // look for a deposit sector near the keep and store there.
                if (!ok && qty > 0 && st == GoodsTransactionStatus.CapacityExceeded)
                {
                    var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(a.Player);
                    if (g.TryFindDepositSector(a.Player, qty, keep.X, keep.Y, out NativeStockpileSector sector, out string w2) && sector.PlayerId == a.Player &&
                        g.TryGetLastSequence(out last, out w2) && last != long.MaxValue)
                    {
                        ok = g.TryExchange(sector, last + 1, qty, gold, out st, out w2) && st == GoodsTransactionStatus.Applied;
                        if (!ok) why = w2;
                    }
                    else why += " / sector search: " + w2;
                }
                if (ok)
                {
                    if (qty > 0) { Interlocked.Add(ref Bought, qty); Interlocked.Add(ref GoldOut, -gold); }
                    else { Interlocked.Add(ref Sold, -qty); Interlocked.Add(ref GoldIn, gold); }
                    LastResult = $"{a.G.Id}: {(qty > 0 ? "bought" : "sold")} {Math.Abs(qty)} for {Math.Abs(gold)} gold";
                    CorePlugin.Log.LogInfo("Market: player " + a.Player + " " + LastResult + ".");
                }
                else
                {
                    Refuse(st == GoodsTransactionStatus.CapacityExceeded || st == GoodsTransactionStatus.LimitReached ? Texts.Get("market.noroom") : $"{a.G.Label()}: {st} {why}");
                    CorePlugin.Log.LogInfo("Market: player " + a.Player + " " + LastResult + $" ({st} {why}; amount {qty}, gold {gold}).");
                }
            }
        }
    }
}
