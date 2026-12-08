// Lord Graphics (xCara): own graphics per AI lord through APIShared. APIShared LordGraphicVariants draws the packages
// under LordVariantPackages; this plugin only registers the folder. Own drawing rules exist where that is not enough:
// the wooden palisade on low walls (Palisade.cs) and the redraw of the ground (Ground.cs). The Stronghold packages
// are built on the user's PC by Converter\convert.bat; no images are shipped.
using System.IO;
using APIShared.Presentation;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace xCara.LordGraphicsDE
{
    [BepInPlugin(Guid, "Lord Graphics", "0.1.0")]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.lordgraphics";
        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            ConfigEntry<bool> enabled = Config.Bind("General", "Enabled", true, "Use the graphics of this mod.");
            ConfigEntry<bool> palisade = Config.Bind("Castle", "LowWallsAsPalisade", true,
                "Draw the low walls of European AI lords as a wooden palisade (needs the converted Stronghold buildings).");
            if (!enabled.Value) return;

            string folder = Path.GetDirectoryName(Info.Location);
            string packages = Path.Combine(folder, "LordVariantPackages");
            Directory.CreateDirectory(packages);
            foreach (string package in Directory.GetDirectories(packages))
            {
                if (!File.Exists(Path.Combine(package, "package.json"))) continue;
                if (!LordGraphicVariants.TryRegisterPackageFolder(Guid, package, out string reason))
                    Log.LogError("Graphics package " + Path.GetFileName(package) + " not available: " + reason);
                else
                    Log.LogInfo("Graphics package " + Path.GetFileName(package) + " registered" + (reason.Length > 0 ? ", notes: " + reason : "."));
            }

            bool buildings = Built(packages, "Stronghold_Buildings");
            bool units = Built(packages, "Stronghold_Units");
            bool ground = Built(packages, "Stronghold_Ground");
            if (!buildings || !units || !ground)
                Log.LogWarning("Stronghold graphics are not built (completely). Close the game and run \""
                    + Path.Combine(folder, "Converter", "convert.bat") + "\". It needs your own copy of Stronghold: Definitive Edition.");

            if (buildings && palisade.Value)
                Palisade.Register(Path.Combine(packages, "Stronghold_Buildings"));
            if (ground)
                Ground.Register();
        }

        // package.json is written by the converter as the last step of a package
        private static bool Built(string packages, string name) => File.Exists(Path.Combine(packages, name, "package.json"));
    }
}
