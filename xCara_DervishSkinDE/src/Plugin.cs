// Dervish Skin (xCara) – Qalandar dervish graphics for the Eunuch (body_eunuch) through APIShared LordGraphicVariants.
// Packages: <plugin>\LordVariantPackages\<package>\package.json + body_eunuch\atlas.png / atlas.json / atlas_m.png.
using System.IO;
using APIShared.Presentation;
using BepInEx;
using BepInEx.Configuration;

namespace xCara.DervishSkinDE
{
    [BepInPlugin(Guid, "Dervish Skin", Version)]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.85.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "xcara.derwischskin";
        public const string Version = "0.1.0";

        private void Awake()
        {
            var enabled = Config.Bind("General", "Enabled", true, "Draw the Eunuch as a Qalandar dervish.");
            string folder = Path.Combine(Path.GetDirectoryName(Info.Location), "LordVariantPackages");
            if (!Directory.Exists(folder)) { Logger.LogError("Folder missing: " + folder); return; }
            if (LordGraphicVariants.TryRegisterPackageFolder(Guid, folder, out string reason))
            {
                Logger.LogInfo("Packages registered from " + folder + (reason.Length > 0 ? " – notes: " + reason : " – no notes."));
                if (!enabled.Value && LordGraphicVariants.TrySetActive(Guid, false, out string r2)) Logger.LogInfo("Switched off (Enabled = false). " + r2);
            }
            else Logger.LogError("LordGraphicVariants not available: " + reason);
        }
    }
}
