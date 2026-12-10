// Own stockpile goods of the xCara mods (xCara Core). A chain declares its goods in Awake (id, label, symbol, stack art,
// placeholder look, sell price) and registers the APIShared stockpile good itself after APIShared is ready (with its own
// ModApiClient, so the good and its save data belong to the chain). Core uses the list for the market tab, the stockpile
// panel, the stack art on stockpile sectors, the bazaar and the AI sale of goods the chain hands to Core.
using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Economy;
using APIShared.Goods;

namespace xCara.Core
{
    public sealed class CoreGood
    {
        /// <summary>Stable English id, also the APIShared stockpile good id ("wax", "candles", "woollen_goods").</summary>
        public readonly string Id;
        public readonly string Owner;
        public readonly Func<string> Label;
        public readonly int StackSize;
        /// <summary>Vanilla good whose stack the sector shows without the mod (0 empty pad, 4 stone, 6 iron, 16 flour …).</summary>
        public readonly int LookGood;
        /// <summary>Symbol PNG without extension (&lt;name&gt;.png / &lt;name&gt;_hover.png), null = Vanilla symbol of LookGood.</summary>
        public string SymbolFile;
        /// <summary>Folder with atlas.png/atlas.json of the own stack art (8 levels over the placeholder images), null = none.</summary>
        public string StackArtFolder;
        /// <summary>Gold for 5 pieces (market sell price and AI sale); buy = sell × Market.BuyFactor.</summary>
        public int SellPrice;
        /// <summary>The good is usable in the running mission (chain admitted and ready).</summary>
        public Func<bool> MissionActive = () => false;
        /// <summary>Core sells this good for AI players over their AIC limit (otherwise the chain does it itself).</summary>
        public bool AiSellByCore;
        /// <summary>Optional: stock the bazaar must leave in the player's stockpile (e.g. candles for the church).</summary>
        public Func<int> BazaarReserve;
        public bool BazaarGood;

        public NativeStockpileGood Handle { get; private set; }
        /// <summary>1-based index in Core's list (claim value in the sector table), set by Declare.</summary>
        public int Index { get; internal set; }

        public CoreGood(string ownerGuid, string id, Func<string> label, int stackSize, int lookGood)
        {
            Owner = ownerGuid; Id = id; Label = label; StackSize = stackSize; LookGood = lookGood;
        }

        public bool IsActive
        {
            get { try { return Handle != null && MissionActive(); } catch { return false; } }
        }

        /// <summary>Use a stockpile good the chain registered itself (same id).</summary>
        public void Bind(NativeStockpileGood good)
        {
            if (good != null) Handle = good;
        }

        /// <summary>Unity, after APIShared is ready, before the first world: register the APIShared stockpile good.</summary>
        public bool TryRegister(ModApiClient api, out string reason)
        {
            var options = new NativeStockpileGoodOptions
            {
                StackSize = StackSize,
                Look = LookGood <= 0 ? NativeStockpileLook.EmptyPad : NativeStockpileLook.VanillaFill(LookGood),
            };
            if (!api.NativeStorage.TryRegisterStockpileGood(Id, options, out NativeStockpileGood good, out reason))
            { reason = $"stockpile good '{Id}' not registered: " + reason; return false; }
            Handle = good;
            reason = string.Empty;
            return true;
        }
    }

    public static class CoreGoods
    {
        public const int MaxGoods = 6;
        private static readonly List<CoreGood> _goods = new List<CoreGood>();

        /// <summary>Awake: declare a good. Returns false if the id exists or the list is full.</summary>
        public static bool Declare(CoreGood good)
        {
            lock (_goods)
            {
                if (good == null || _goods.Exists(g => g.Id == good.Id)) return false;
                if (_goods.Count >= MaxGoods) { CorePlugin.Log.LogWarning($"Goods: '{good.Id}' refused, at most {MaxGoods} own goods."); return false; }
                _goods.Add(good);
                good.Index = _goods.Count;
                return true;
            }
        }

        /// <summary>All declared goods in declaration order (copy).</summary>
        public static CoreGood[] All { get { lock (_goods) return _goods.ToArray(); } }

        public static CoreGood Find(string id) { lock (_goods) return _goods.Find(g => g.Id == id); }

        public static CoreGood ByIndex(int index) { lock (_goods) return index >= 1 && index <= _goods.Count ? _goods[index - 1] : null; }

        /// <summary>At least one declared good is usable in the running mission.</summary>
        public static bool AnyActive { get { foreach (CoreGood g in All) if (g.IsActive) return true; return false; } }
    }
}
