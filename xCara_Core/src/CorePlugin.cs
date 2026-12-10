// xCara Core – shared parts of the xCara economy mods (Honey & Candles, Sheep & Cloth, later chains).
//
// Order (everything native is "fail closed": if something does not fit, the game stays Vanilla and there is a log line):
//   Awake          – config, translations, bazaar button; the chains register their parts in their own Awake (Core is loaded
//                    first, BepInEx dependency) and announce themselves with AddChain.
//   native step    – as soon as CrusaderDE.dll is loaded (Script Extender LibraryLoaded) AND every chain's Awake is done
//                    (callback posted to the Unity thread in Core's Awake): check the DLL hash, write the registered AIV mappers and AI farm-list values, then the chains'
//                    own native sites (their onLibraryLoaded, in load order).
//   API step       – after the native step and APIShared readiness (Unity thread): goods simulation, stockpile panel, AI
//                    farm-list watcher, then every chain's onApiReady (goods, variants, ticks), then the finish:
//   finish         – bazaar (only with registered goods), popularity row, market tab, stack-art repaint. Agreements are
//                    always registered (equal on every machine).
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using APIShared;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;

namespace xCara.Core
{
    [BepInPlugin(Guid, "xCara Core", Version)]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]
    public sealed class CorePlugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.core";
        public const string Version = "1.0.0";
        internal static readonly ModApiClient Api = ApiShared.ForMod(Guid);

        public static ManualLogSource Log { get; private set; }
        private static SynchronizationContext _unity;
        /// <summary>Folder of xCara_Core.dll.</summary>
        public static string Folder { get; private set; } = "";
        /// <summary>Look of the own buildings and stacks of every xCara package: "crusader" (default) or "stronghold".</summary>
        public static string BuildingStyle { get; private set; } = "crusader";
        /// <summary>Folder of an art set in the style: name (crusader) or name + "_Stronghold".</summary>
        public static string StyleFolder(string modFolder, string name) =>
            System.IO.Path.Combine(modFolder, "Grafik", BuildingStyle == "stronghold" ? name + "_Stronghold" : name);

        private sealed class Chain { public string Guid; public Action<IntPtr> OnLibraryLoaded; public Action OnApiReady; }
        private static readonly List<Chain> Chains = new List<Chain>();
        private static int _library, _started, _nativeDone, _apiReady, _apiStep;
        private static IntPtr _module;

        private static ConfigEntry<bool> _bazaarOn, _marketOn, _stackArtOn;
        private static VariantUi _bazaarUi;

        private void Awake()
        {
            Log = Logger;
            _unity = SynchronizationContext.Current;
            Folder = Path.GetDirectoryName(Info.Location) ?? "";

            BuildingStyle = Config.Bind("Graphics", "BuildingStyle", "crusader", new ConfigDescription(
                "Look of the own buildings (bazaar, sheepfold, weaver, candle maker) and stacks of all xCara packages: crusader (desert, " +
                "palm roofs) or stronghold (European, straw and shingle roofs). Restart needed.",
                new AcceptableValueList<string>("crusader", "stronghold"))).Value;
            Texts.Setting = Config.Bind("General", "Language", "auto", new ConfigDescription(
                "Language of the visible texts of the xCara mods: auto (game language), de or en.",
                new AcceptableValueList<string>("auto", "de", "en"))).Value;
            Texts.Load(Path.Combine(Folder, "Localization"));

            const string b = "Bazaar";
            _bazaarOn = Config.Bind(b, "Enabled", true,
                "Bazaar = marked inn without innkeeper (button on the food-processing page): hands out the luxury goods of the installed " +
                "chains (candles, woollen goods …) to the citizens and gives popularity. Without a chain it stays invisible. Restart needed.");
            Bazaar.StockMax = Config.Bind(b, "StockMax", 20, new ConfigDescription("Maximum stock per bazaar and good.", new AcceptableValueRange<int>(1, 200))).Value;
            Bazaar.CitizensPerBazaar = Config.Bind(b, "CitizensPerBazaar", 60, new ConfigDescription("Citizens one stocked bazaar supplies.", new AcceptableValueRange<int>(1, 500))).Value;
            Bazaar.ConsumeSeconds = Config.Bind(b, "ConsumeSeconds", 30, new ConfigDescription("Game seconds per consumed piece and good.", new AcceptableValueRange<int>(1, 250))).Value;
            Bazaar.MaxCoverage = Config.Bind(b, "MaxCoverage", 4, new ConfigDescription("Popularity at 100 % coverage (points; ale max 8).", new AcceptableValueRange<int>(0, 20))).Value;
            Bazaar.PerSort = Config.Bind(b, "PerSort", 1, new ConfigDescription("Extra popularity per offered good (points).", new AcceptableValueRange<int>(0, 10))).Value;

            const string m = "Market";
            _marketOn = Config.Bind(m, "Enabled", true, "Buy and sell the own goods in the resources tab of the market. Sell price = the chain's price.");
            MarketUi.BuyFactor = Config.Bind(m, "BuyFactor", 2, new ConfigDescription("Buy price = sell price × factor (Vanilla about 2).", new AcceptableValueRange<int>(1, 5))).Value;

            const string s = "Stockpile";
            StockpileUi.X = Config.Bind(s, "RowX", StockpileUi.DefaultX, "Stockpile panel: left edge of the second row with the own goods (pixels in the 800×170 panel).").Value;
            StockpileUi.Y = Config.Bind(s, "RowY", StockpileUi.DefaultY, "Stockpile panel: top edge of the second row with the own goods (pixels).").Value;
            StockpileUi.VanillaLift = Config.Bind(s, "VanillaLift", StockpileUi.DefaultLift, "Stockpile panel: the Vanilla goods row moves up by this many pixels while the own row is shown (the title is hidden then).").Value;
            StockpileUi.NumberPull = Config.Bind(s, "VanillaNumberPull", StockpileUi.DefaultPull, "Stockpile panel: the Vanilla numbers move up this many pixels more than their icons (closer to them).").Value;
            _stackArtOn = Config.Bind(s, "StackArt", true, "Own stack images for the own goods on stockpile sectors (only where the good lies). Off = the Vanilla placeholder stack. Presentation only.");

            const string ai = "AI";
            CoreSim.AiSell = Config.Bind(ai, "Sell", true,
                "AI players with a market sell own goods above their AIC limit trade_resources_at once the surplus exceeds trade_minimum " +
                "(like the native rule). Restart needed; same on every machine.").Value;
            CoreSim.AiSellSeconds = Config.Bind(ai, "SellSeconds", 20, new ConfigDescription("Game seconds between two sale checks.", new AcceptableValueRange<int>(5, 300))).Value;
            AiFarmList.HopsCount = Config.Bind(ai, "HopsCountAsFarm", true,
                "AI hop farms count against max_farms and the peasants-per-farm ratio (UCP3 \"Fix AI hop farm counting\"; Vanilla does not count hops). " +
                "Native site 0xB81C2 (with a counted farm-list value) or 0xB81E2. Restart needed; same on every machine.").Value;
            AiFarmList.MaxFailures = Config.Bind(ai, "FarmListMaxFailures", 2, new ConfigDescription(
                "If the AI finds no place for a farm-list value of a chain so many times in a row, Core advances its farm list by one " +
                "(otherwise it builds no farms any more). 0 = off.", new AcceptableValueRange<int>(0, 10))).Value;

            if (_bazaarOn.Value)
            {
                Bazaar.V.PendingPlayer = AivMappers.Register(173, 92, "bazaar (inn 5×5)");
                _bazaarUi = new VariantUi(Bazaar.V, "xCaraBuildBazaar", 414, 6, "ButtonBuildInn", "STRUCT_INN", 92,
                    () => Texts.Get("bazaar.title"), Bazaar.PanelLine1, Bazaar.PanelLine2, "ButtonBuildInn", 10f,
                    StyleFolder(Folder, Path.Combine("UI", "knoepfe")), "bazaar");
                _bazaarUi.Tooltip.Body = () => Texts.Get("bazaar.tooltip");
                VariantArt.Register(Guid, Bazaar.V, StyleFolder(Folder, "Basar"), "tile_buildings2", 7, 427, 5, 2);
            }
            else Log.LogInfo("Bazaar off (Bazaar.Enabled = false).");

            CrusaderLibrary.Instance.LibraryLoaded += OnLibraryLoaded;   // fires immediately if already loaded
            Api.WhenReady(_ => { Interlocked.Exchange(ref _apiReady, 1); Post(ApiStep); });
            // Unity does not call Start/Update of the BepInEx plugins in this game. The chainloader runs every plugin's Awake in one
            // synchronous loop, so a callback posted now runs after the Awake of every chain.
            Post(AfterAllAwakes);
        }

        private static void AfterAllAwakes()
        {
            if (_stackArtOn.Value) { try { StackArt.Register(); } catch (Exception e) { Log.LogError("Stack art: registration failed: " + e); } }
            Interlocked.Exchange(ref _started, 1);
            NativeStep();
        }

        /// <summary>Awake of a chain: announce it with its native step (CrusaderDE.dll loaded, called once, maybe off the Unity
        /// thread) and its API step (Unity thread, after Core's API step, before Core's finish).</summary>
        public static void AddChain(string guid, Action<IntPtr> onLibraryLoaded, Action onApiReady)
        {
            lock (Chains) Chains.Add(new Chain { Guid = guid, OnLibraryLoaded = onLibraryLoaded, OnApiReady = onApiReady });
            Log.LogInfo($"Chain '{guid}' registered.");
        }

        private static void OnLibraryLoaded(CrusaderLibraryLoadContext context)
        {
            _module = context.ModuleHandle;
            if (Interlocked.Exchange(ref _library, 1) != 0) return;
            if (NativePatches.TryVerifyImage(context.ModuleHandle, out string refusal)) Log.LogInfo("CrusaderDE.dll is the audited build (SHA-256 checked).");
            else Log.LogWarning("Native parts NOT active, the game stays Vanilla there: " + refusal);
            NativeStep();
        }

        private static void NativeStep()
        {
            if (Volatile.Read(ref _library) == 0 || Volatile.Read(ref _started) == 0) return;
            if (Interlocked.Exchange(ref _nativeDone, 2) != 0) return;   // 2 = running
            try
            {
                Install("AIV mappers", () => AivMappers.TryInstall(_module, out string sum, out string why) ? sum : throw new Refused(why));
                Install("AI farm list", () => AiFarmList.TryInstall(_module, out string sum, out string why) ? sum : throw new Refused(why));
                if (AiFarmList.HopsCount && !AiFarmList.HopsActive)
                    Install("Hop counting", () => AiFarmList.TryInstallHops(_module, out string sum, out string why) ? sum : throw new Refused(why));
                else if (!AiFarmList.HopsCount) Log.LogInfo("Hop counting off (AI.HopsCountAsFarm = false) – Vanilla.");
                foreach (Chain c in ChainList())
                {
                    try { c.OnLibraryLoaded?.Invoke(_module); }
                    catch (Exception e) { Log.LogError($"Chain '{c.Guid}': native step failed: " + e); }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _nativeDone, 1);
                Post(ApiStep);
            }
        }

        private sealed class Refused : Exception { public Refused(string m) : base(m) { } }

        private static void Install(string name, Func<string> install)
        {
            try { Log.LogInfo($"{name} – native sites active: " + install()); }
            catch (Refused r) { Log.LogWarning($"{name} NOT active (stays Vanilla): " + r.Message); }
            catch (Exception e) { Log.LogError($"{name} NOT active (exception): " + e); }
        }

        private static Chain[] ChainList() { lock (Chains) return Chains.ToArray(); }

        // Unity thread: after the native step and APIShared readiness.
        private static void ApiStep()
        {
            if (Volatile.Read(ref _nativeDone) != 1 || Volatile.Read(ref _apiReady) == 0) return;
            if (Interlocked.Exchange(ref _apiStep, 1) != 0) return;
            if (CoreSim.TryStart(Api, out string reason)) Log.LogInfo("Goods simulation active (stockpile sectors, stocks, AI sale" + (CoreSim.AiSell ? $" every {CoreSim.AiSellSeconds} s" : " off") + ").");
            else Log.LogWarning("Goods simulation NOT active: " + reason);
            if (CoreGoods.All.Length > 0) StockpileUi.Register();
            if (AiFarmList.IsInstalled)
            {
                if (APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "ai-farm-watch", _ => AiFarmList.Tick(), out string w))
                    Log.LogInfo($"AI farm list: hang guard active (advance after {AiFarmList.MaxFailures} failures).");
                else Log.LogWarning("AI farm list: hang guard NOT active: " + w);
                if (!Api.TryGetMissionLifecycle(out IMissionLifecycleCapability lifecycle, out NativeCapabilityDiagnostic diag) ||
                    !lifecycle.TryRegisterObserver("ai-farm-mission", _ => AiFarmList.Reset(), _ => AiFarmList.Reset(), null, out diag))
                    Log.LogWarning($"AI farm list: mission observer not available ({diag?.State}): {diag?.Reason}.");
            }
            foreach (Chain c in ChainList())
            {
                try { c.OnApiReady?.Invoke(); }
                catch (Exception e) { Log.LogError($"Chain '{c.Guid}': API step failed: " + e); }
            }
            Finish();
        }

        private static void Finish()
        {
            try
            {
                if (_bazaarUi != null)
                {
                    if (Bazaar.TryStart(Api, out string why))
                    {
                        _bazaarUi.RegisterPanel();
                        try { BazaarReport.Register(); } catch (Exception e) { Log.LogError("Bazaar row in the popularity report NOT registered: " + e); }
                        Log.LogInfo($"Bazaar active: goods {string.Join(", ", Array.ConvertAll(Bazaar.Goods, g => g.Id))}, agreement '{Bazaar.FeatureId}'.");
                    }
                    else Log.LogInfo("Bazaar NOT active: " + why);
                }
            }
            catch (Exception e) { Log.LogError("Bazaar NOT active (exception): " + e); }
            finally
            {
                try { Bazaar.V.Admission.Register(Bazaar.FeatureId); }
                catch (Exception e) { Log.LogError("Bazaar: agreement not registered: " + e.Message); }
            }
            if (_marketOn.Value && CoreGoods.All.Length > 0)
            {
                try { MarketUi.Register(); }
                catch (Exception e) { Log.LogError("Market: NOT registered (exception): " + e); }
            }
            try { VariantArt.RegisterPoll(); }
            catch (Exception e) { Log.LogError("Variant art: repaint NOT hooked (exception): " + e); }
            try { StackArt.RegisterPoll(); }
            catch (Exception e) { Log.LogError("Stack art: repaint NOT hooked (exception): " + e); }
            Log.LogInfo($"xCara Core ready: {ChainList().Length} chain(s), {CoreGoods.All.Length} own good(s).");
        }

        /// <summary>For other classes: forward to the Unity thread (catches exceptions).</summary>
        public static void PostToUnity(Action a) => Post(a);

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
