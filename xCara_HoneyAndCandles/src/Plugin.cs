// Honey & Candles (xCara) – beehive, honey, wax, candle maker, candles, church. Built on xCara Core.
//
// From BienenstockDE 0.21.0 (prototype). Parts:
//   Beehive (STRUCT_BEE_HIVE 102 / MAPPER_BEE_HIVE 323) buildable (farm page, own graphic), produces honey into the granary
//   (APIShared NativeStorage); honey is the fifth food (HonigEssen: native sites P1–P3); visible beekeeper (Imker).
//   Candle maker = marked brewery (Kerzen*), candles in chapel/church/cathedral (Kirche*), candle chain (Kette*): wax and candles
//   as stockpile goods, the beekeeper alternates honey and wax, the candle maker's brewer fetches wax and brings candles.
// Registered with xCara Core: stockpile goods "wax" and "candles" (market, stockpile panel, stack art), bazaar good "candles",
// AI farm-list value 102 → 323, ground rule of the beehive, layout and images of the two build buttons.
// Order: Awake (config, Core registrations) → Core's native step calls OnLibraryLoaded (DLL loaded, every mod started) →
// Core's API step calls OnApiReady (Unity thread) → Core finishes (bazaar, market). Everything native is "fail closed".
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    [BepInPlugin(Guid, "Honey & Candles", Version)]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]
    [BepInDependency(CorePlugin.Guid, "1.0.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.honeyandcandles";
        public const string Version = "1.0.0";
        private static readonly ModApiClient Api = ApiShared.ForMod(Guid);

        internal static ManualLogSource Log;
        private static SynchronizationContext _unity;
        internal static string Folder = "";

        /// <summary>Symbol PNG of this mod without extension (Grafik\UI\symbole\&lt;name&gt;).</summary>
        internal static string Symbol(string name) => Path.Combine(Folder, "Grafik", "UI", "symbole", name);

        private static ConfigEntry<bool> _aktiv;
        private static ConfigEntry<int> _kacheln, _menueZeile;
        private static ConfigEntry<bool> _kostenAnpassen;
        private static ConfigEntry<int> _holz, _stein, _eisen, _pech, _gold;
        private static ConfigEntry<bool> _honigAn, _honigEssbar, _honigArbeiter, _debugProtokoll;
        private static ConfigEntry<int> _honigIntervall, _honigPuffer;
        private static ConfigEntry<bool> _bodenRegel;
        private static ConfigEntry<int> _bodenMin, _bodenRandKi;
        private static ConfigEntry<bool> _kiFarmliste, _kiZaehltAlsFarm;

        private static volatile bool _nativeAktiv;
        private static BuildMenuAvailabilityRule _regel;
        private static CoreGood _waxGood, _candleGood;

        // Costs we replaced at mission start (given back at mission end).
        private static readonly Dictionary<eGoods, int> _kostenVorher = new Dictionary<eGoods, int>();
        private static readonly Dictionary<eGoods, int> _kostenGesetzt = new Dictionary<eGoods, int>();

        private static ConstructionCostTarget Ziel => ConstructionCostTarget.FromStructure(eStructs.STRUCT_BEE_HIVE);

        private void Awake()
        {
            Log = Logger;
            _unity = SynchronizationContext.Current;
            Folder = Path.GetDirectoryName(Info.Location) ?? "";
            Texts.Load(Path.Combine(Folder, "Localization"));

            const string a = "General";
            _aktiv = Config.Bind(a, "Enabled", true,
                "Beehive buildable, honey production. Off = nothing is patched for the beehive, the game stays Vanilla. Restart needed.");
            _kacheln = Config.Bind("Beehive", "TileSize", 3, new ConfigDescription(
                "Footprint in tiles (side length). Only 3 fits the graphic; 2 and 4 are experimental. Restart needed.",
                new AcceptableValueList<int>(2, 3, 4)));

            const string bo = "Ground";
            _bodenRegel = Config.Bind(bo, "FertileOnly", true,
                "Beehive only on fertile ground (like farms): every tile grass, at least MinOasisOrThickGrass of them oasis or thick grass. " +
                "Applies to player and AI. Restart needed.");
            _bodenMin = Config.Bind(bo, "MinOasisOrThickGrass", 5, new ConfigDescription(
                "Minimum tiles with oasis or thick grass under the beehive (3x3 = 9 tiles).", new AcceptableValueRange<int>(0, 16)));
            _bodenRandKi = Config.Bind(bo, "AiEdge", 1, new ConfigDescription(
                "AI only: so many tiles around the beehive must be free of buildings, farmland, fences, walls and raised ground " +
                "(walking gap for peasants). 0 = off. Only with FertileOnly. Restart needed.", new AcceptableValueRange<int>(0, 3)));

            const string bb = "FlowerBeds";
            Honig.BedBonusOn = Config.Bind(bb, "Bonus", true,
                "Flower beds (good things, type 66, every garden size) of the owner within the radius raise the honey and wax amount of the " +
                "beehive (beekeeper mode). Restart needed.").Value;
            Honig.BedRadius = Config.Bind(bb, "Radius", 8, new ConfigDescription(
                "Maximum distance in tiles between beehive and bed (edge to edge).", new AcceptableValueRange<int>(1, 30))).Value;
            Honig.BedPercent = Config.Bind(bb, "PercentPerBed", 10, new ConfigDescription(
                "More honey/wax per bed in percent.", new AcceptableValueRange<int>(1, 100))).Value;
            Honig.BedMaxPercent = Config.Bind(bb, "MaxPercent", 50, new ConfigDescription(
                "Maximum bonus in percent.", new AcceptableValueRange<int>(1, 200))).Value;
            BlumenBoden.An = Config.Bind(bb, "FlowerGround", true,
                "Presentation only: free ground tiles around finished beehives show flowers (denser near the beehive), they disappear " +
                "when it is torn down. No building block, local.").Value;
            BlumenBoden.Radius = Honig.BedRadius;

            const string ki = "AI";
            _kiFarmliste = Config.Bind(ki, "FarmListBeehive", true,
                "Value 102 in the AIC farm list (farm_types) builds a beehive like a farm (placed freely, only on fertile ground). " +
                "Off = 102 does nothing like in Vanilla. Restart needed.");
            _kiZaehltAlsFarm = Config.Bind(ki, "BeehiveCountsAsFarm", true,
                "AI beehives count like wheat/apple/dairy against the farm limit (max_farms) and the peasants-per-farm ratio. Restart needed.");

            const string m = "BuildMenu";
            _menueZeile = Config.Bind(m, "Row", 3, new ConfigDescription(
                "Build-menu page of the beehive button: 3 = farms (default), 6 = food processing, 11 = good things.",
                new AcceptableValueList<int>(3, 6, 11)));

            const string k = "Costs";
            _kostenAnpassen = Config.Bind(k, "Custom", false,
                "Off = costs from the native cost table (row 102; 30 gold). On = the values below, for every player (human and AI) from mission start.");
            _holz = Config.Bind(k, "Wood", 0, Menge());
            _stein = Config.Bind(k, "Stone", 0, Menge());
            _eisen = Config.Bind(k, "Iron", 0, Menge());
            _pech = Config.Bind(k, "Pitch", 0, Menge());
            _gold = Config.Bind(k, "Gold", 30, Menge());

            const string h = "Honey";
            _honigAn = Config.Bind(h, "Production", true,
                "Finished beehives produce honey and store it in their owner's granary (counts towards the 250 places). Restart needed.");
            _honigIntervall = Config.Bind(h, "IntervalSeconds", 90, new ConfigDescription(
                "Game seconds per honey and beehive without beekeeper (40 native ticks = 1 s). Restart needed.", new AcceptableValueRange<int>(10, 250)));
            _honigPuffer = Config.Bind(h, "BufferMax", 3, new ConfigDescription(
                "Honey a beehive keeps without granary/room; with a full buffer production rests. Restart needed.", new AcceptableValueRange<int>(1, 20)));
            _honigArbeiter = Config.Bind(h, "Beekeeper", true,
                "Visible beekeeper: every beehive hires a worker who alternately carries a load of honey to the granary and (with the candle " +
                "chain) a load of wax to the stockpile; production only with the beekeeper present. Off = old timer (honey goes straight " +
                "into the granary, no worker). Restart needed.");
            _honigEssbar = Config.Bind(h, "Edible", true,
                "Honey in the granary is the fifth food: counts as a sort (variety), is eaten in turn with bread/cheese/meat/apples (same rate, " +
                "rations like Vanilla) and counts towards the total. Five sorts give +1 popularity over four. Needs Honey.Production. Restart needed.");
            _debugProtokoll = Config.Bind("Debug", "Log", false, "One summary line per game minute about honey production and eating in the log.");

            KetteVorbereiten();
            KerzenVorbereiten();
            KircheVorbereiten();

            CorePlugin.AddChain(Guid, OnLibraryLoaded, OnApiReady);

            if (!_aktiv.Value)
            {
                Log.LogInfo("Honey & Candles: beehive and honey are off (General.Enabled = false).");
                return;
            }

            BienenstockGrafik.Registrieren(Config, Guid, Info.Location, _kacheln.Value);

            HudButton.ScreenRow = _menueZeile.Value;
            HudButton.MarginX = 394f;
            HudButton.MarginY = 12f;
            HudButton.RelayoutFarms = false;   // xCara Core lays out the page
            BuildMenuLayout.Register(HudButton.ButtonName, "ButtonBuildHopsFarm", 12f);
            UiImages.RegisterButton(HudButton.ButtonName, CorePlugin.StyleFolder(Folder, Path.Combine("UI", "knoepfe")), "bienenstock");
            try { HudButton.Install(new Harmony(Guid)); }
            catch (Exception e)
            {
                Log.LogError("Harmony patches for the beehive button failed – beehive not active: " + e);
                return;
            }

            if (_bodenRegel.Value) GroundRules.Register(eMappers.MAPPER_BEE_HIVE, _kacheln.Value, _bodenMin.Value, _bodenRandKi.Value);
            else Log.LogInfo("Beehive ground rule off (Ground.FertileOnly = false) – beehive buildable everywhere.");
            if (_kiFarmliste.Value) AiFarmList.Register(102, (int)eMappers.MAPPER_BEE_HIVE, costStub: true, countsAsFarm: _kiZaehltAlsFarm.Value, name: "beehive");
            else Log.LogInfo("AI farm list: value 102 off (AI.FarmListBeehive = false).");

            HonigEssen.RegisterSaveData();   // always (every machine alike), before the first load
            Imker.RegisterSaveData();
            Kette.RegisterSaveData();
        }

        // ================================================================ Candle maker (variant of the brewery)

        private static ConfigEntry<bool> _kerzenAn, _kerzenAiv;
        private static bool _kerzenUiOk;

        private void KerzenVorbereiten()
        {
            const string kz = "CandleMaker";
            _kerzenAn = Config.Bind(kz, "Enabled", true,
                "Candle maker: own button next to the brewery (food processing). It builds a real brewery that the mod marks as candle maker: " +
                $"no beer, own title and graphic. New breweries of human players hire their brewer only after {Kerzen.HoldTicks / 40} game seconds. " +
                "Off = breweries stay Vanilla. Restart needed.");
            var grafik = Config.Bind("Graphics", "CandleMaker", true,
                "Own graphic for candle makers (marked breweries only; normal breweries stay). Presentation only. Restart needed.");
            var vorschau = Config.Bind("Graphics", "CandleMakerPreview", true,
                "The build preview under the mouse also shows the candle maker graphic in candle mode (experimental). Restart needed.");
            _kerzenAiv = Config.Bind("AI", "AivMapper172", true,
                "AI castle plans: an AIV step with mapper 172 builds a brewery that becomes a candle maker at once (4×4). " +
                "Native sites 0xC7C28, 0x6A2D0, 0x89A54. Off = mapper 172 stays unbuildable like in Vanilla. Restart needed.");
            HonigKornspeicher.Load(Info.Location);   // honey visible in the granary (independent of the candle maker)
            if (!_kerzenAn.Value)
            {
                Log.LogInfo("Candle maker off (CandleMaker.Enabled = false) – breweries stay Vanilla.");
                return;
            }
            KerzenUi.Relayout = false;   // xCara Core lays out the page
            BuildMenuLayout.Register("xCaraBuildCandleMaker", "ButtonBuildBrewer", 10f);
            UiImages.RegisterButton("xCaraBuildCandleMaker", CorePlugin.StyleFolder(Folder, Path.Combine("UI", "knoepfe")), "kerzenzieher");
            if (grafik.Value) KerzenGrafik.Registrieren(Guid, Info.Location, vorschau.Value);
            else Log.LogInfo("Graphics.CandleMaker off – candle maker looks like a brewery.");
            try { KerzenUi.Install(new Harmony(Guid + ".candles")); _kerzenUiOk = true; }
            catch (Exception e) { Log.LogError("Candle maker: Harmony patches failed – candle maker not active: " + e); }
            try
            {
                RolloverTexts.Register(new RolloverTexts.Entry
                {
                    Name = "CandleMaker", Hovered = () => KerzenUi.ButtonHovered, Placing = () => KerzenUi.PlacementMode,
                    Title = () => Texts.Get("candles.maker.title"), Body = () => Texts.Get("candles.maker.tooltip"),
                    Consumes = Symbol("wachs"), Produces = Symbol("kerzen"),
                });
            }
            catch (Exception e) { Log.LogError("Candle maker: tooltip texts not registered: " + e); }
        }

        private static void KerzenNachApiBereit()
        {
            try
            {
                if (_kerzenAn.Value && _kerzenUiOk)
                {
                    if (Kerzen.TryStart(Api, out string grund))
                    {
                        Log.LogInfo($"Candle maker active: variant of the brewery (type 18), table '{Kerzen.TableId}' / save '{Kerzen.SaveId}', " +
                                    $"hold {Kerzen.HoldTicks} ticks, agreement '{Kerzen.FeatureId}'.");
                        KerzenUi.RegisterPanel();
                        KerzenGrafik.VorschauRegistrieren(Guid);
                    }
                    else Log.LogWarning("Candle maker NOT active (breweries stay Vanilla): " + grund);
                }
            }
            catch (Exception e) { Log.LogError("Candle maker NOT active (exception): " + e); }
            finally
            {
                try { Kerzen.Admission.Register(Kerzen.FeatureId); }
                catch (Exception e) { Log.LogError("Candle maker: agreement not registered – stays off: " + e.Message); }
            }
        }

        // ================================================================ Candles in church buildings

        private static ConfigEntry<bool> _kirchenAn;

        private void KircheVorbereiten()
        {
            const string kz = "Church";
            _kirchenAn = Config.Bind(kz, "Enabled", true,
                "Candles in chapel, church and cathedral: church buildings with candles and a present priest lengthen the blessing and raise " +
                "the blessing coverage of their owner; candles burn down over time. Without candles everything stays exactly Vanilla (AI " +
                "included). Off = no native site. Restart needed.");
            var test = Config.Bind(kz, "TestSupply", false,
                "Test/debug source: allows the chore \"church-candles-fill\" (test plugin) that puts candles into an own church building " +
                "or empties it. For tests only; part of the agreement.");
            var s = new KircheLogic.Settings();
            string[] names = { "Chapel", "Church", "Cathedral" };
            for (int g = 0; g < KircheLogic.Sizes; g++)
            {
                s.DurationPercent[g] = Config.Bind(kz, "DurationPercent" + names[g], s.DurationPercent[g], new ConfigDescription(
                    $"Blessing duration of a priest from a {names[g].ToLowerInvariant()} with candles in percent of Vanilla (8000 ticks = 200 game seconds). Restart needed.",
                    new AcceptableValueRange<int>(100, 400))).Value;
                s.BonusPoints[g] = Config.Bind(kz, "Bonus" + names[g], s.BonusPoints[g], new ConfigDescription(
                    $"Highest extra on \"% blessed\" (percentage points) when every {names[g].ToLowerInvariant()} of the player has candles; " +
                    "proportional for some. Also at 0 % blessed. Result at most 100 %. Restart needed.", new AcceptableValueRange<int>(0, 50))).Value;
                s.BurnSeconds[g] = Config.Bind(kz, "BurnSeconds" + names[g], s.BurnSeconds[g], new ConfigDescription(
                    $"Game seconds per burnt candle in a {names[g].ToLowerInvariant()} (only while its priest is present). Restart needed.",
                    new AcceptableValueRange<int>(10, 250))).Value;
                s.Capacity[g] = Config.Bind(kz, "StockMax" + names[g], s.Capacity[g], new ConfigDescription(
                    $"Maximum candle stock per {names[g].ToLowerInvariant()}. Restart needed.", new AcceptableValueRange<int>(1, 250))).Value;
            }
            Kirche.Configure(s, test.Value, _debugProtokoll.Value);
        }

        // Native sites only with Church.Enabled.
        private static void KircheLibraryLoaded(IntPtr module)
        {
            try
            {
                if (!_kirchenAn.Value)
                    Log.LogInfo("Church candles off (Church.Enabled = false) – churches stay Vanilla.");
                else if (Kirche.TryInstall(Guid, module, out string summary, out string refusal))
                    Log.LogInfo("Church candles – native sites active: " + summary);
                else
                    Log.LogWarning("Church candles NOT active, churches stay Vanilla: " + refusal);
            }
            catch (Exception e) { Log.LogError("Church candles NOT active (exception), churches stay Vanilla: " + e); }
        }

        // Route and agreement always (every machine alike).
        private static void KircheNachApiBereit()
        {
            KircheChore.Register(Api);
            try
            {
                if (_kirchenAn.Value && Kirche.IsPatched)
                {
                    if (Kirche.TryStart(Api, out string grund))
                        Log.LogInfo($"Church candles active: table '{Kirche.TableId}' / save '{Kirche.SaveId}', agreement '{Kirche.FeatureId}'" +
                                    (Kirche.TestFillConfigured ? "; test source (Church.TestSupply) ON." : "; test source off."));
                    else
                        Log.LogWarning("Church candles NOT active (native sites stay, behave like Vanilla without candles): " + grund);
                }
            }
            catch (Exception e) { Log.LogError("Church candles NOT active (exception): " + e); }
            finally
            {
                try { Kirche.Admission.Register(Kirche.FeatureId); }
                catch (Exception e) { Log.LogError("Church candles: agreement not registered – stay off: " + e.Message); }
            }
        }

        // ================================================================ Candle chain

        private static ConfigEntry<bool> _ketteAn;

        private void KetteVorbereiten()
        {
            const string h = "Honey", kz = "CandleMaker", l = "Stockpile", ch = "Church";
            var s = new Kette.Settings();
            _ketteAn = Config.Bind("Chain", "Enabled", true,
                "Candle chain: wax and candles as stockpile goods. The beekeeper alternates a load of honey (granary) and a load of wax " +
                "(stockpile); the candle maker hires a brewer who fetches wax from the stockpile and brings candles. Needs Honey.Beekeeper and " +
                "CandleMaker.Enabled. Off = no wax, candle maker without worker. Restart needed.");
            var accept = new AcceptableValueRange<int>(1, 30);
            s.HoneyPerLoad = Config.Bind(h, "HoneyPerLoad", s.HoneyPerLoad, new ConfigDescription(
                "Honey per beekeeper load in the campaign (he carries 3 pieces; per piece HoneyPerLoad/3 is booked). In skirmish he carries 4.5 " +
                "on average like the dairy farmer → 1.5 times. Default 7 with 43+42 s ≈ cheese of a dairy farm. Restart needed.", accept)).Value;
            s.WaxPerLoad = Config.Bind(h, "WaxPerLoad", s.WaxPerLoad, new ConfigDescription(
                "Wax per beekeeper load in the campaign (conversion like honey). Default 2 ≈ iron of an iron mine. Restart needed.", accept)).Value;
            s.HoneySeconds = Config.Bind(h, "HoneySeconds", s.HoneySeconds, new ConfigDescription(
                "Game seconds until the next honey load (only with beekeeper). Restart needed.", new AcceptableValueRange<int>(10, 250))).Value;
            s.WaxSeconds = Config.Bind(h, "WaxSeconds", s.WaxSeconds, new ConfigDescription(
                "Game seconds until the next wax load. The beekeeper alternates honey/wax; a cycle lasts HoneySeconds + WaxSeconds. Restart needed.",
                new AcceptableValueRange<int>(10, 250))).Value;
            s.CandlesPerWax = Config.Bind(kz, "CandlesPerWax", s.CandlesPerWax, new ConfigDescription(
                "Candles per piece the candle maker's brewer delivers. Like hops → ale: 1 wax gives 1 piece in the campaign, 1.5 on average in " +
                "skirmish (native yield); brewing time like the brewery. Restart needed.", new AcceptableValueRange<int>(1, 5))).Value;
            var looks = new AcceptableValueList<int>(0, 2, 3, 4, 6, 7, 9, 14, 16);
            s.WaxLookGood = Config.Bind(l, "WaxPlaceholder", 4, new ConfigDescription(
                "Vanilla good whose stack a wax sector shows natively (grows with the amount; visible without the mod, replaced by the own wax " +
                "graphic with xCara Core stack art): 0 = empty, 2 planks, 3 hops, 4 stone (default, stack 48 like wax), 6 iron, 7 pitch, 9 wheat, " +
                "14 ale, 16 flour. Restart needed.", looks)).Value;
            s.CandleLookGood = Config.Bind(l, "CandlePlaceholder", 16, new ConfigDescription(
                "Like WaxPlaceholder for candle sectors; default 16 flour (stack 32 like candles). Restart needed.", looks)).Value;
            s.PriestFetch = Config.Bind(ch, "PriestFetches", true,
                "Between his blessing rounds the priest fetches candles from the stockpile and brings them to his church when its stock is below " +
                "FetchBelowPercent. Needs Chain.Enabled and Church.Enabled. AI churches fetch only with AI.CandleChain. Restart needed.").Value;
            s.FetchBelowPercent = Config.Bind(ch, "FetchBelowPercent", s.FetchBelowPercent, new ConfigDescription(
                "Fetch when the church's candle stock is below this share of its maximum (percent). Default 50. Restart needed.",
                new AcceptableValueRange<int>(10, 100))).Value;
            s.AiChain = Config.Bind("AI", "CandleChain", true,
                "AI uses the candle chain: AI beehives deliver wax while the AI has a candle maker (AIV mapper 172) and its stockpile is below " +
                "WaxMax/CandleMax; AI priests fetch candles. Off = no wax for the AI, AI churches never fetch. Restart needed.").Value;
            s.AiWaxMax = Config.Bind("AI", "WaxMax", s.AiWaxMax, new ConfigDescription(
                "AI beehives load no more wax once the AI has so much wax in the stockpile (48 = one full sector). Restart needed.",
                new AcceptableValueRange<int>(1, 480))).Value;
            s.AiCandleMax = Config.Bind("AI", "CandleMax", s.AiCandleMax, new ConfigDescription(
                "Like WaxMax for the AI's candles (32 = one full sector). Restart needed.", new AcceptableValueRange<int>(1, 480))).Value;
            s.AiSell = CoreSim.AiSell;                 // xCara Core [AI] Sell / SellSeconds
            s.AiSellSeconds = CoreSim.AiSellSeconds;
            s.WaxSellPrice = Config.Bind("Prices", "Wax", s.WaxSellPrice, new ConfigDescription(
                "Gold for 5 wax (market sell price and AI sale; like the market table: hops 40, stone 35, pitch 50).", new AcceptableValueRange<int>(0, 500))).Value;
            s.CandleSellPrice = Config.Bind("Prices", "Candles", s.CandleSellPrice, new ConfigDescription(
                "Gold for 5 candles (ale 50, flour 50, bows 75).", new AcceptableValueRange<int>(0, 500))).Value;
            int reserve = Config.Bind("Bazaar", "CandleReserve", 10, new ConfigDescription(
                "The bazaar takes candles only while more than so many lie in the stockpile (the church goes first).", new AcceptableValueRange<int>(0, 500))).Value;
            Kette.Configure(s);

            string stacks = Path.Combine(Folder, "Grafik");
            _waxGood = new CoreGood(Guid, Kette.WaxId, () => Texts.Get("honey.good.wax"), Kette.WaxStack, s.WaxLookGood)
            {
                SymbolFile = Symbol("wachs"), StackArtFolder = Path.Combine(stacks, "Lager_Wachs"), SellPrice = s.WaxSellPrice,
                MissionActive = () => Kette.MissionActive,
            };
            _candleGood = new CoreGood(Guid, Kette.CandleId, () => Texts.Get("honey.good.candles"), Kette.CandleStack, s.CandleLookGood)
            {
                SymbolFile = Symbol("kerzen"), StackArtFolder = Path.Combine(stacks, "Lager_Kerzen"), SellPrice = s.CandleSellPrice,
                MissionActive = () => Kette.MissionActive, BazaarGood = true, BazaarReserve = () => reserve,
            };
            if (_ketteAn.Value) { CoreGoods.Declare(_waxGood); CoreGoods.Declare(_candleGood); }
        }

        // Native sites at the native step (after the beekeeper), only with CandleMaker.Enabled and Chain.Enabled.
        private static void KetteInstallieren(IntPtr module)
        {
            if (!_ketteAn.Value || !_kerzenAn.Value || !_honigAn.Value || !_honigArbeiter.Value)
            {
                Log.LogInfo("Candle chain off (Chain.Enabled/CandleMaker.Enabled/Honey.Production/Honey.Beekeeper) – no wax, candle maker without production.");
                return;
            }
            try
            {
                if (Kette.TryInstall(Guid, module, out string summary, out string refusal))
                    Log.LogInfo("Candle chain – native sites active: " + summary);
                else
                    Log.LogWarning("Candle chain NOT active (no wax, candle maker without production): " + refusal);
            }
            catch (Exception e) { Log.LogError("Candle chain NOT active (exception): " + e); }
        }

        private static void KetteNachApiBereit()
        {
            try
            {
                if (!Kette.IsInstalled) return;
                if (!Honig.WorkerMode) { Log.LogWarning("Candle chain NOT active: beekeeper mode not running."); return; }
                if (!Kerzen.IsActive) { Log.LogWarning("Candle chain NOT active: candle maker not running."); return; }
                if (!Api.TryGetNativeWorldReads(out NativeWorldReadClient reads, out NativeCapabilityDiagnostic d))
                { Log.LogWarning($"Candle chain NOT active: engine monitor not available ({d?.State}): {d?.Reason}"); return; }
                if (!Kette.TryStart(Api, reads.SyncRoot, out string grund)) { Log.LogWarning("Candle chain NOT active: " + grund); return; }
                if (!Kette.BindHiveTable(Honig.Table)) { Log.LogWarning("Candle chain NOT active: beehive table does not fit (entry size/capacity)."); return; }
                if (!Kette.BindCandleTable(Kerzen.Table)) { Log.LogWarning("Candle chain NOT active: candle maker table does not fit (entry size/capacity)."); return; }
                _waxGood.Bind(Kette.Wax);
                _candleGood.Bind(Kette.Candles);
                Kette.Settings s = Kette.Current;
                int cycle = s.HoneySeconds + s.WaxSeconds;
                Log.LogInfo($"Candle chain active: stockpile goods '{Kette.WaxId}' (stack {Kette.WaxStack}) and '{Kette.CandleId}' (stack {Kette.CandleStack}); " +
                            $"beekeeper alternates {s.HoneyPerLoad} honey ({s.HoneySeconds} s) / {s.WaxPerLoad} wax ({s.WaxSeconds} s) per campaign load = " +
                            $"{KetteLogic.PerMinute(s.HoneyPerLoad, cycle):0.00} honey and {KetteLogic.PerMinute(s.WaxPerLoad, cycle):0.00} wax per game minute " +
                            $"(skirmish ×1.5); candle maker 1 wax → {s.CandlesPerWax} candle(s) per piece; agreement '{Kette.FeatureId}'.");
            }
            catch (Exception e) { Log.LogError("Candle chain NOT active (exception): " + e); }
            finally
            {
                try { Kette.Admission.Register(Kette.FeatureId); }
                catch (Exception e) { Log.LogError("Candle chain: agreement not registered – stays off: " + e.Message); }
            }
        }

        // Unity: end the candle mode when the hand no longer holds the brewery (read only, cheap).
        private void Update()
        {
            if (_kerzenAn != null && _kerzenAn.Value) { KerzenUi.Poll(); KerzenGrafik.Poll(); }
        }

        /// <summary>For other classes: forward to the Unity thread (catches exceptions).</summary>
        internal static void PostToUnity(Action a) => Post(a);

        private static ConfigDescription Menge() => new ConfigDescription("Amount (0–1000).", new AcceptableValueRange<int>(0, 1000));

        // ================================================================ xCara Core steps

        // Core's native step: CrusaderDE.dll is loaded, every mod has started, no mission yet. Core checked the DLL hash and
        // wrote its own sites (AI farm list with value 102, AIV mappers).
        private static void OnLibraryLoaded(IntPtr module)
        {
            Kerzen.ModuleHandle = module;
            KircheLibraryLoaded(module);
            if (!_aktiv.Value) return;
            try
            {
                if (BeehivePatches.TryApply(Guid, module, _kacheln.Value, out string summary, out string refusal))
                {
                    _nativeAktiv = true;
                    HudButton.Active = true;
                    Log.LogInfo("Beehive active: " + summary);
                    ImkerInstallieren(module);
                    NahrungInstallieren(module);
                    KetteInstallieren(module);
                    KerzenAivInstallieren(module);
                }
                else Log.LogWarning("Beehive NOT active, game stays Vanilla: " + refusal);
            }
            catch (Exception e) { Log.LogError("Beehive NOT active (exception), game stays Vanilla: " + e); }
        }

        // Core's API step (Unity thread): everything that needs APIShared, before Core registers bazaar and market.
        private static void OnApiReady()
        {
            try { NachApiBereit(); }
            finally
            {
                KerzenNachApiBereit();
                KircheNachApiBereit();
                KetteNachApiBereit();
            }
        }

        // Candle maker in the AIV: mapper 172 → brewery that becomes a candle maker at once.
        private static void KerzenAivInstallieren(IntPtr module)
        {
            if (!_kerzenAn.Value || !_kerzenAiv.Value) { Log.LogInfo("Candle maker in the AIV off (CandleMaker.Enabled/AI.AivMapper172)."); return; }
            try
            {
                if (KerzenAiv.TryInstall(Guid, module, out string summary, out string refusal))
                    Log.LogInfo("Candle maker in the AIV – native sites active: " + summary);
                else
                    Log.LogWarning("Candle maker in the AIV NOT active (mapper 172 stays unbuildable): " + refusal);
            }
            catch (Exception e) { Log.LogError("Candle maker in the AIV NOT active (exception): " + e); }
        }

        // Visible beekeeper: tables + delivery site now (before the first mission). If it fails, the timer stays.
        private static void ImkerInstallieren(IntPtr module)
        {
            if (!_honigAn.Value || !_honigArbeiter.Value)
            {
                Log.LogInfo("Beekeeper off (Honey.Production/Honey.Beekeeper) – honey via the timer without worker.");
                return;
            }
            try
            {
                if (Imker.TryInstall(Guid, module, out string summary, out string refusal))
                    Log.LogInfo("Beekeeper – native sites active: " + summary);
                else
                    Log.LogWarning("Beekeeper NOT active, honey via the timer: " + refusal);
            }
            catch (Exception e) { Log.LogError("Beekeeper NOT active (exception), honey via the timer: " + e); }
        }

        // Edible honey: native sites P1–P3 now (before the first mission); runtime starts after APIShared is ready.
        private static void NahrungInstallieren(IntPtr module)
        {
            if (!_honigAn.Value || !_honigEssbar.Value)
            {
                Log.LogInfo("Eating honey off (Honey.Production/Honey.Edible) – food stays Vanilla.");
                return;
            }
            try
            {
                if (HonigEssen.TryInstall(Guid, module, out string summary, out string refusal))
                    Log.LogInfo("Edible honey – native sites active: " + summary);
                else
                    Log.LogWarning("Eating honey NOT active, food stays Vanilla: " + refusal);
            }
            catch (Exception e) { Log.LogError("Eating honey NOT active (exception), food stays Vanilla: " + e); }
        }

        private static void NachApiBereit()
        {
            if (!_aktiv.Value) return;   // like BienenstockDE: beehive and honey off → no honey parts at all
            // Always and on every machine alike (APIShared compares the stable routes before a multiplayer start).
            try { HonigSchalter.Register(Api); }
            catch (Exception e) { Log.LogError("Honey switch: chore route NOT registered (exception): " + e); }
            try { HonigUi.Register(); }
            catch (Exception e) { Log.LogError("Honey UI NOT registered (exception, e.g. missing assembly): " + e); }
            try { HonigKornspeicher.RegisterPoll(); }
            catch (Exception e) { Log.LogError("Honey in the granary: not hooked (exception): " + e); }
            try { BlumenBoden.PollRegistrieren(); }
            catch (Exception e) { Log.LogError("Flower ground: registration failed: " + e); }
            if (!_nativeAktiv)
            {
                HonigZulassungRegistrieren();
                Log.LogInfo("APIShared ready, but the native beehive patches are not active – no build-menu rule.");
                return;
            }

            if (BuildMenuAvailability.TryRegister(Guid, "beehive", out _regel, out string grund) &&
                _regel.TrySetDecision((int)eMappers.MAPPER_BEE_HIVE, BuildMenuAvailabilityDecision.Allow, out grund))
                Log.LogInfo("Build menu: mapper 323 (beehive) allowed via APIShared BuildMenuAvailability.");
            else
                Log.LogWarning("BuildMenuAvailability not available: " + grund + " (the button then follows only the map rule).");

            if (ConstructionCosts.TryGetDefault(Ziel, out ConstructionCostValues v, out string kGrund))
                Log.LogInfo($"Native cost row 102 (default): wood {v.Wood}, stone {v.Stone}, iron {v.Iron}, pitch {v.Pitch}, gold {v.Gold}." +
                            (_kostenAnpassen.Value ? $" Replaced from mission start by wood {_holz.Value}, stone {_stein.Value}, iron {_eisen.Value}, pitch {_pech.Value}, gold {_gold.Value}." : ""));
            else
                Log.LogWarning("Cost row 102 not readable: " + kGrund);

            if (!Api.TryGetMissionLifecycle(out IMissionLifecycleCapability lifecycle, out NativeCapabilityDiagnostic diag) ||
                !lifecycle.TryRegisterObserver("beehive-mission", BeiStart, BeiEnde, null, out diag))
                Log.LogWarning($"Mission observer not available ({diag?.State}): {diag?.Reason}. Map rule and costs are not set.");

            try { HonigStarten(); }
            finally { HonigZulassungRegistrieren(); }   // only now the effective mode (Honig.WorkerMode) is known
        }

        // Take the beekeeper tables back when the beekeeper mode does not run (before the first mission).
        private static void ImkerTabellenZurueck(string warum)
        {
            if (!Imker.TablesActive) return;
            if (Imker.TryRevertTables(out string grund))
                Log.LogWarning("Beekeeper tables reverted (beehives hire nobody): " + warum);
            else
                Log.LogError("Beekeeper tables NOT reverted (" + grund + "): " + warum + " – beehives bind peasants without honey.");
        }

        private static void HonigStarten()
        {
            if (!_honigAn.Value) { Log.LogInfo("Honey production off (Honey.Production = false)."); return; }
            if (!Api.TryGetNativeWorldReads(out NativeWorldReadClient reads, out NativeCapabilityDiagnostic d))
            {
                Log.LogWarning($"Honey production NOT active: engine monitor not available ({d?.State}): {d?.Reason}");
                ImkerTabellenZurueck("no honey production");
                return;
            }
            bool imker = Imker.TablesActive;
            if (imker && !Honig.TryPrepareWorkers(Api, out string vGrund))
            {
                imker = false;
                ImkerTabellenZurueck("beekeeper requirement missing: " + vGrund);
            }
            Honig.HiveSize = _kacheln.Value;
            if (Honig.TryStart(Api, reads.SyncRoot, _honigIntervall.Value, _honigPuffer.Value, imker, _debugProtokoll.Value, Kette.Current, out string grund))
                Log.LogInfo($"Honey production active: good '{Honig.GoodId}' in the granary (NativeStorage), table '{Honig.SaveId}'" +
                            (Honig.WorkerMode
                                ? $"; beekeeper mode: 1 worker per beehive, {Honig.HoneyPerLoad} honey per campaign load every {Honig.HoneySeconds} s " +
                                  $"(a wax window of {Honig.WaxSeconds} s in between)."
                                : $"; timer mode (no worker): 1 honey per {_honigIntervall.Value} game seconds, buffer {_honigPuffer.Value}."));
            else
            {
                Log.LogWarning("Honey production NOT active: " + grund);
                ImkerTabellenZurueck("no honey production");
                return;
            }

            if (!HonigEssen.IsPatched) return;   // reason already in the log (native step)
            if (HonigEssen.TryStart(Api, reads.SyncRoot, _debugProtokoll.Value, out grund))
                Log.LogInfo($"Edible honey: fifth sort in turn, taken in the simulation tick, +{HonigEssen.VarietyBonusFifthType} popularity (internal) with five sorts.");
            else
                Log.LogWarning("Eating honey NOT active (native sites stay, behave like Vanilla without honey): " + grund);
        }

        // Agreement: both honey functions are "required"; the feature ids carry every result-relevant setting. Always registered,
        // also with honey off here (readiness 0 → unequal machines are refused before the start).
        private static void HonigZulassungRegistrieren()
        {
            try
            {
                Kette.Settings k = Kette.Current;
                Honig.Admission.Register($"honey-production-v6-i{_honigIntervall.Value}-b{_honigPuffer.Value}-w{(Honig.WorkerMode ? 1 : 0)}" +
                                         $"-h{k.HoneyPerLoad}.{k.HoneySeconds}-x{k.WaxPerLoad}.{k.WaxSeconds}" +
                                         $"-g{(_bodenRegel.Value ? 1 : 0)}.{_bodenMin.Value}.{_bodenRandKi.Value}" +
                                         $"-a{(AiFarmList.IsInstalled && _kiFarmliste.Value ? 1 : 0)}.{AiFarmList.MaxFailures}.{(AiFarmList.CountsAsFarm ? 1 : 0)}" + Honig.BedBonusId);
                HonigEssen.Admission.Register($"honey-food-v2-p{HonigEssen.VarietyBonusFifthType}");
                if (!Api.TryGetMissionLifecycle(out IMissionLifecycleCapability lifecycle, out NativeCapabilityDiagnostic diag) ||
                    !lifecycle.TryRegisterObserver("honey-admission", null,
                        n => { Honig.Admission.OnEnd(n); Imker.ResetRing(); Imker.DiscardSaved(n?.Context?.SessionId ?? 0); HonigEssen.OnEnd(n); },
                        n => { if (Honig.Admission.OnInitialization(n)) Imker.ResetRing(); HonigEssen.OnInitialization(n); }, out diag))
                    Log.LogWarning($"Honey: mission observer not available ({diag?.State}): {diag?.Reason} – honey stays off in every mission.");
            }
            catch (Exception e)
            {
                Log.LogError("Honey: agreement not registered – honey stays off in every mission: " + e.Message);
            }
        }

        private static void BeiStart(MissionLifecycleNotification n) { Honig.MissionChanged(); Post(() => MissionStart(n)); }
        private static void BeiEnde(MissionLifecycleNotification n) { Honig.MissionChanged(); Post(KostenZurueck); }

        private static void MissionStart(MissionLifecycleNotification n)
        {
            if (!_nativeAktiv) return;
            // Map rule word (GameMapRulesInfo.r_BeeHiveAvailable): maps cannot enable the beehive in the editor, so it is usually 0
            // and APIShared's Allow alone would keep the button locked.
            var spieler = GamePlayerManagerAPI.Instance;
            if (!spieler.GetBuildingAvailability(eMappers.MAPPER_BEE_HIVE))
            {
                spieler.SetBuildingAvailability(eMappers.MAPPER_BEE_HIVE, true);
                Log.LogInfo($"Mission start ({n.Context?.MapName}): map rule beehive set to available.");
            }
            if (_kostenAnpassen.Value) KostenSetzen();
        }

        private static void KostenSetzen()
        {
            var werte = new Dictionary<eGoods, int>
            {
                { eGoods.STORED_WOOD_PLANKS, _holz.Value },
                { eGoods.STORED_STONE_BLOCKS, _stein.Value },
                { eGoods.STORED_IRON_INGOTS, _eisen.Value },
                { eGoods.STORED_PITCH_RAW, _pech.Value },
                { eGoods.STORED_GOLD, _gold.Value },
            };
            if (!ConstructionCosts.TryGetCurrent(Ziel, out ConstructionCostValues vorher, out string grund))
            {
                Log.LogWarning("Costs not set (current values not readable): " + grund);
                return;
            }
            _kostenVorher.Clear();
            _kostenGesetzt.Clear();
            foreach (var w in werte)
            {
                int alt = vorher.GetAmount(w.Key);
                if (alt == w.Value) continue;
                if (ConstructionCosts.TrySetCurrent(Ziel, w.Key, w.Value, out grund))
                {
                    _kostenVorher[w.Key] = alt;
                    _kostenGesetzt[w.Key] = w.Value;
                }
                else Log.LogWarning($"Cost {w.Key} not set: {grund}");
            }
            if (_kostenGesetzt.Count > 0)
                Log.LogInfo($"Beehive costs set: wood {_holz.Value}, stone {_stein.Value}, iron {_eisen.Value}, pitch {_pech.Value}, gold {_gold.Value}.");
        }

        // Restore only values that still hold what we wrote (another writer may have changed them since).
        private static void KostenZurueck()
        {
            if (_kostenGesetzt.Count == 0) return;
            if (ConstructionCosts.TryGetCurrent(Ziel, out ConstructionCostValues jetzt, out _))
                foreach (var w in _kostenGesetzt)
                    if (jetzt.GetAmount(w.Key) == w.Value)
                        ConstructionCosts.TrySetCurrent(Ziel, w.Key, _kostenVorher[w.Key], out _);
            _kostenGesetzt.Clear();
            _kostenVorher.Clear();
        }

        // APIShared callbacks may arrive off the Unity thread → forward.
        private static void Post(Action a)
        {
            if (_unity == null) { Safe(a); return; }
            _unity.Post(_ => Safe(a), null);
        }

        private static void Safe(Action a)
        {
            try { a(); } catch (Exception e) { Log.LogError("Error: " + e); }
        }
    }
}
