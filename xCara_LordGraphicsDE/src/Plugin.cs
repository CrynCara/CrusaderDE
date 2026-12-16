// Lord Graphics (xCara): own graphics per lord through APIShared. APIShared LordGraphicVariants draws the packages
// under LordVariantPackages; this plugin registers the folder. Own drawing rules exist where that is not enough:
// the wooden palisade on low walls and the corner cap fallback (Palisade.cs), units on the wooden keep (Keep.cs), the land of European lords with its soft transition, fertile land,
// side faces, rocks and cliffs (Ground.cs), their trees (Trees.cs) and their colours on the minimap (Minimap.cs). The Stronghold graphics are built on the user's PC
// by Converter\convert.bat; no images are shipped.
using System.IO;
using APIShared.Presentation;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace xCara.LordGraphicsDE
{
    [BepInPlugin(Guid, "Lord Graphics", "0.3.1")]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.lordgraphics";
        private const string OldGround = "Stronghold_Ground";   // ground package of 0.1.x, replaced by the folder Ground
        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            ConfigEntry<bool> enabled = Config.Bind("General", "Enabled", true, "Use the graphics of this mod.");
            ConfigEntry<bool> palisade = Config.Bind("Castle", "LowWallsAsPalisade", true,
                "Draw the low walls of European lords as a wooden palisade (needs the converted Stronghold buildings).");
            ConfigEntry<string> ownWalls = Config.Bind("Castle", "OwnWallLords", "",
                "Further custom lords with their own walls, names separated by commas: no palisade, no raised units on the keep. " +
                "Lords named in a package with a tile_walls or tile_castle folder (customLords, aiLords) are exempt already.");
            ConfigEntry<bool> wholeMap = Config.Bind("Land", "WholeMap", true,
                "Split the whole map by the nearest keep: the territories of European lords become Stronghold land, with a soft " +
                "transition at the border. Off: only the area around their buildings.");
            ConfigEntry<bool> sides = Config.Bind("Land", "SideFaces", true,
                "Side faces of raised tiles and cliffs in Stronghold look on the land of European lords.");
            ConfigEntry<bool> trees = Config.Bind("Land", "Trees", true,
                "Trees and shrubs in Stronghold look on the land of European lords (oak, pine, birch instead of palms).");
            ConfigEntry<bool> minimap = Config.Bind("Land", "Minimap", true,
                "Show the land of European lords on the minimap in the colours of the Stronghold ground.");
            if (!enabled.Value) return;

            string folder = Path.GetDirectoryName(Info.Location);
            string packages = Path.Combine(folder, "LordVariantPackages");
            string groundFolder = Path.Combine(folder, "Ground"), treeFolder = Path.Combine(folder, "Trees");
            bool ground = File.Exists(Path.Combine(groundFolder, "complete.json"));
            Directory.CreateDirectory(packages);
            IncludeHumanPlayers(packages);
            foreach (string package in Directory.GetDirectories(packages))
            {
                if (!File.Exists(Path.Combine(package, "package.json"))) continue;
                if (ground && Path.GetFileName(package) == OldGround)
                {
                    Log.LogInfo("Old ground package " + OldGround + " skipped (replaced by the folder Ground).");
                    continue;
                }
                if (!LordGraphicVariants.TryRegisterPackageFolder(Guid, package, out string reason))
                    Log.LogError("Graphics package " + Path.GetFileName(package) + " not available: " + reason);
                else
                    Log.LogInfo("Graphics package " + Path.GetFileName(package) + " registered" + (reason.Length > 0 ? ", notes: " + reason : "."));
            }
            VideoMemoryOnly();
            Culture.Register();

            bool buildings = Built(packages, "Stronghold_Buildings");
            bool units = Built(packages, "Stronghold_Units");
            bool treesBuilt = File.Exists(Path.Combine(treeFolder, "complete.json"));
            if (!buildings || !units || !ground || !treesBuilt)
                Log.LogWarning("Stronghold graphics are not built (completely). Close the game and run \""
                    + Path.Combine(folder, "Converter", "convert.bat") + "\". It needs your own copies of Stronghold: Definitive Edition "
                    + "and Stronghold Crusader: Definitive Edition.");

            Palisade.ReadOwnWalls(packages, ownWalls.Value);
            if (buildings && palisade.Value)
                Palisade.Register(Path.Combine(packages, "Stronghold_Buildings"));
            if (buildings) Keep.Register(Config);
            if (ground)
            {
                if (minimap.Value) Minimap.Register();
                Ground.WholeMap = wholeMap.Value;
                Ground.Register(groundFolder, sides.Value);
                if (treesBuilt && trees.Value) Trees.Register(treeFolder);
            }
            Log.LogInfo($"Textures of ground and trees: {Textures.FromDds} BC7 (DDS), {Textures.FromPng} PNG.");
        }

        // package.json is written by the converter as the last step of a package
        private static bool Built(string packages, string name) => File.Exists(Path.Combine(packages, name, "package.json"));

        // Packages built by the converter before 0.3.0 select AI lords only. Add the rule for human players to them, so that nobody has
        // to convert again (the converter writes the same line since 0.3.0).
        private static void IncludeHumanPlayers(string packages)
        {
            foreach (string name in new[] { "Stronghold_Buildings", "Stronghold_Units" })
            {
                string file = Path.Combine(packages, name, "package.json");
                try
                {
                    if (!File.Exists(file)) continue;
                    string text = File.ReadAllText(file);
                    if (text.Contains("\"cultures\"") || text.Contains("\"includeHumans\"")) continue;
                    int brace = text.IndexOf('{');
                    if (brace < 0) continue;
                    File.WriteAllText(file, text.Insert(brace + 1, "\"cultures\": [\"European\"], \"includeHumans\": true, "));
                    Log.LogInfo("Graphics package " + name + " now also covers human players with a European lord.");
                }
                catch (System.Exception e) { Log.LogWarning("Graphics package " + name + " could not be extended to human players: " + e.Message); }
            }
        }

        // APIShared loads the package atlases readable, so Unity keeps a second full RGBA copy in main memory (several GB for
        // these packages). The pixels are never read back (team colour masks only go to the shader), so drop that copy.
        private static void VideoMemoryOnly()
        {
            int n = 0; long mb = 0;
            foreach (UnityEngine.Texture2D t in UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Texture2D>())
            {
                if (t == null || !t.isReadable || !t.name.StartsWith("LordVariant_")) continue;
                mb += (long)t.width * t.height * 4 >> 20;
                t.Apply(false, true);
                n++;
            }
            Log.LogInfo("Memory: " + n + " atlases kept on the graphics card only (" + mb + " MB freed).");
        }
    }
}
