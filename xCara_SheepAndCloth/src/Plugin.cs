// Sheep & Cloth (xCara) – sheepfold with a herd, weaver, woollen goods. Built on xCara Core.
//
// From BienenstockDE 0.21.0 (sheep chain stages 2–5):
//   Sheepfold = marked hunter's hut on grass (button on the farm page): the hunter becomes a shepherd, does not hunt and keeps a
//   herd on the pasture around the hut (Schaeferei.cs, APIShared Wildlife/Herds).
//   Weaver = marked tanner (button on the weapons page): goes to his player's herd, shears an animal and weaves woollen goods, a
//   stockpile good (Weber.cs, native sites "Weaver.CowSearch").
// Registered with xCara Core: stockpile good "woollen_goods" (market, stockpile panel, stack art, AI sale, bazaar good), the two
// building variants with their build buttons, AIV mappers 174 (sheepfold) and 188 (weaver), AI farm-list value 7 → mapper 174.
using System;
using System.IO;
using System.Threading;
using APIShared;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using SHCDESE.Interop;
using xCara.Core;

namespace xCara.SheepAndCloth
{
    [BepInPlugin(Guid, "Sheep & Cloth", Version)]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]
    [BepInDependency(CorePlugin.Guid, "1.0.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.sheepandcloth";
        public const string Version = "1.0.0";
        private static readonly ModApiClient Api = ApiShared.ForMod(Guid);

        internal static ManualLogSource Log;
        private static SynchronizationContext _unity;
        internal static string Folder = "";

        private static ConfigEntry<bool> _schaeferAn, _weberAn;
        private static VariantUi _schaeferUi, _weberUi;

        private void Awake()
        {
            Log = Logger;
            _unity = SynchronizationContext.Current;
            Folder = Path.GetDirectoryName(Info.Location) ?? "";
            Texts.Load(Path.Combine(Folder, "Localization"));
            string buttons = CorePlugin.StyleFolder(Folder, Path.Combine("UI", "knoepfe"));

            const string s = "Sheepfold";
            _schaeferAn = Config.Bind(s, "Enabled", true,
                "Sheepfold = marked hunter's hut on grass (button on the farm page): the hunter becomes a shepherd, does not hunt and keeps " +
                "a herd on the pasture around the hut. Restart needed.");
            Schaeferei.Deckel = Config.Bind(s, "HerdMax", 12, new ConfigDescription("Maximum animals per herd.", new AcceptableValueRange<int>(2, 30))).Value;
            Schaeferei.StartTiere = Config.Bind(s, "StartAnimals", 2, new ConfigDescription("Animals of a new herd.", new AcceptableValueRange<int>(1, 10))).Value;
            Schaeferei.WeideRadius = Config.Bind(s, "PastureRadius", 14, new ConfigDescription("Radius of the pasture around the sheepfold (tiles).", new AcceptableValueRange<int>(5, 30))).Value;
            Schaeferei.NeuSekunden = Config.Bind(s, "NewHerdSeconds", 60, new ConfigDescription("Game seconds until a new herd when the old one died out.", new AcceptableValueRange<int>(0, 250))).Value;
            Schaeferei.Stamm = Config.Bind(s, "BreedingStock", 6, new ConfigDescription("Own hunters hunt only animals above this stock.", new AcceptableValueRange<int>(0, 30))).Value;
            Schaeferei.JagdRegel = Config.Bind(s, "HuntRule", true, "Foreign hunters never hunt managed herds, own hunters only above the breeding stock.").Value;

            const string w = "Weaver";
            _weberAn = Config.Bind(w, "Enabled", true,
                "Weaver = marked tanner (button on the weapons page): fetches no cows but goes to his own sheepfold herd, shears an animal and " +
                "weaves woollen goods (stockpile good). Needs the sheepfold. Restart needed.");
            Weber.WollSekunden = Config.Bind(w, "WoolSeconds", 180, new ConfigDescription("Game seconds until an animal's wool has grown back.", new AcceptableValueRange<int>(10, 1800))).Value;
            Weber.WebSekunden = Config.Bind(w, "WeaveSeconds", 20, new ConfigDescription("Game seconds of weaving per shearing.", new AcceptableValueRange<int>(1, 250))).Value;
            Weber.WollwarenJeSchur = Config.Bind(w, "GoodsPerShearing", 2, new ConfigDescription("Woollen goods per sheared animal.", new AcceptableValueRange<int>(1, 10))).Value;
            Weber.WollwarenPlatzhalter = Config.Bind("Stockpile", "WoollenGoodsPlaceholder", 6, new ConfigDescription(
                "Vanilla good whose stack a woollen-goods sector shows without the mod (0 empty, 6 iron …). Only with 6 (iron, 48 levels) " +
                "xCara Core shows the own wool stacks. Restart needed.", new AcceptableValueList<int>(0, 2, 3, 4, 6, 7, 9, 14, 16))).Value;
            string roof = Config.Bind("Stockpile", "WoolStackRoof", "auto", new ConfigDescription(
                "Look of the woollen-goods stacks: auto (like xCara Core Graphics.BuildingStyle), crusader (palm roof) or stronghold (straw roof). Restart needed.",
                new AcceptableValueList<string>("auto", "crusader", "stronghold"))).Value;
            if (roof == "auto") roof = CorePlugin.BuildingStyle;
            int price = Config.Bind("Prices", "WoollenGoods", 60, new ConfigDescription(
                "Gold for 5 woollen goods (market sell price and AI sale).", new AcceptableValueRange<int>(0, 500))).Value;
            bool farmList = Config.Bind("AI", "FarmListSheepfold", true,
                "Value 7 (type hunter's hut) in the AIC farm list builds a sheepfold like a farm (freely on grass, via mapper 174). " +
                "Does not count against max_farms (like hops). Restart needed.").Value;

            Weber.Good = new CoreGood(Guid, Weber.WoolId, () => Texts.Get("sheep.good.woollen"), Weber.WoolStack, Weber.WollwarenPlatzhalter)
            {
                SymbolFile = Path.Combine(Folder, "Grafik", "UI", "symbole", "wollwaren"),
                StackArtFolder = Path.Combine(Folder, "Grafik", roof == "stronghold" ? "Lager_Wolle_Stronghold" : "Lager_Wolle"),
                SellPrice = price, AiSellByCore = true, BazaarGood = true,
                MissionActive = () => Weber.V.IsActive && Weber.V.Admission.Active,
            };

            if (!_schaeferAn.Value) Log.LogInfo("Sheepfold off (Sheepfold.Enabled = false).");
            else
            {
                Schaeferei.V.PendingPlayer = AivMappers.Register(174, 78, "sheepfold (hunter's hut 3×3)");
                Func<string> l1 = () => Texts.Get("sheep.fold.line1");
                Func<string> l2 = () => Texts.Format("sheep.fold.line2", Schaeferei.Deckel);
                _schaeferUi = new VariantUi(Schaeferei.V, "xCaraBuildSheepfold", 420, 3, "ButtonBuildHunter", "STRUCT_HUNTERS_HUT", 78,
                    () => Texts.Get("sheep.fold.title"), l1, l2, "ButtonBuildBeeHive", 12f, buttons, "schaeferei");
                _schaeferUi.Tooltip.Body = () => Texts.Get("sheep.fold.tooltip");
                VariantArt.Register(Guid, Schaeferei.V, CorePlugin.StyleFolder(Folder, "Schaeferei"), "tile_buildings2", 7, 560, 3, 1, 3288);   // 3288…3280: second image set of the hunter's hut
                if (farmList) AiFarmList.Register(7, 174, costStub: false, countsAsFarm: false, name: "sheepfold");
                else Log.LogInfo("AI farm list: value 7 off (AI.FarmListSheepfold = false).");
            }
            if (!_weberAn.Value || !_schaeferAn.Value) Log.LogInfo("Weaver off.");
            else
            {
                Weber.V.PendingPlayer = AivMappers.Register(188, 85, "weaver (tanner 4×4)");
                Func<string> l1 = () => Texts.Get("sheep.weaver.line1");
                Func<string> l2 = () => Texts.Format("sheep.weaver.line2", Weber.WollwarenJeSchur, Weber.WollSekunden, Weber.State);
                _weberUi = new VariantUi(Weber.V, "xCaraBuildWeaver", 421, -1, "ButtonBuildTanner", "STRUCT_TANNERS_WORKSHOP", 85,
                    () => Texts.Get("sheep.weaver.title"), l1, l2, "ButtonBuildArmourer", 10f, buttons, "weber");
                _weberUi.Tooltip.Body = () => Texts.Get("sheep.weaver.tooltip");
                _weberUi.Tooltip.Produces = Path.Combine(Folder, "Grafik", "UI", "symbole", "wollwaren");
                WeberStatusUi.Install();
                VariantArt.Register(Guid, Weber.V, CorePlugin.StyleFolder(Folder, "Weber"), "tile_workshops", 8, 1729, 4, 18);
                CoreGoods.Declare(Weber.Good);
            }

            CorePlugin.AddChain(Guid, OnLibraryLoaded, OnApiReady);
        }

        // xCara Core's native step: CrusaderDE.dll loaded, every mod started (Core wrote the AIV mappers and farm-list values).
        private static void OnLibraryLoaded(IntPtr module)
        {
            Schaeferei.ModuleHandle = module;   // the herd limit needs the module
            if (_weberUi == null) return;
            try
            {
                if (Weber.TryInstall(Guid, module, out string summary, out string refusal)) Log.LogInfo("Weaver – native sites active: " + summary);
                else Log.LogWarning("Weaver NOT active: " + refusal);
            }
            catch (Exception e) { Log.LogError("Weaver NOT active (exception): " + e); }
        }

        // xCara Core's API step (Unity thread), before Core registers bazaar and market.
        private static void OnApiReady()
        {
            SchaefereiStarten();
            WeberStarten();
        }

        private static void SchaefereiStarten()
        {
            try
            {
                if (_schaeferUi == null) return;
                if (!Schaeferei.TryStart(Api, out string grund)) { Log.LogWarning("Sheepfold NOT active: " + grund); return; }
                _schaeferUi.RegisterPanel();
                Log.LogInfo($"Sheepfold active: agreement '{Schaeferei.FeatureId}'.");
            }
            catch (Exception e) { Log.LogError("Sheepfold NOT active (exception): " + e); }
            finally
            {
                try { Schaeferei.V.Admission.Register(Schaeferei.FeatureId); }
                catch (Exception e) { Log.LogError("Sheepfold: agreement not registered: " + e.Message); }
            }
        }

        private static void WeberStarten()
        {
            try
            {
                if (_weberUi == null || !Weber.IsInstalled) return;
                if (!Schaeferei.V.IsActive) { Log.LogWarning("Weaver NOT active: sheepfold not running."); return; }
                if (!Weber.TryStart(Api, out string grund)) { Log.LogWarning("Weaver NOT active: " + grund); return; }
                _weberUi.RegisterPanel();
                Log.LogInfo($"Weaver active: stockpile good '{Weber.WoolId}', agreement '{Weber.FeatureId}'.");
            }
            catch (Exception e) { Log.LogError("Weaver NOT active (exception): " + e); }
            finally
            {
                try { Weber.V.Admission.Register(Weber.FeatureId); }
                catch (Exception e) { Log.LogError("Weaver: agreement not registered: " + e.Message); }
            }
        }

        /// <summary>For other classes: forward to the Unity thread (catches exceptions).</summary>
        internal static void PostToUnity(Action a)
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
