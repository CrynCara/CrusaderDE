// Speed & Input (xCara) - BepInEx plugin for Stronghold Crusader: Definitive Edition.
// Combines the former True Game Speed (SpeedPart: a speed above 90 really arrives, minimap and Script Extender savings) and
// Responsive Input (InputPart: the next step starts at the click, short frame queue, NVIDIA Reflex) in one plugin with one Harmony
// instance and one freeze guard. Both parts are started in the order the two plugins used to load (input first), so every patch keeps
// its place in the chain.
using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    [BepInPlugin(Guid, "Speed & Input", Version)]
    [BepInIncompatibility("xcara.truegamespeedde")]
    [BepInIncompatibility("xcara.responsiveinputde")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.speedandinputde";
        public const string Version = "0.5.0";
        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            var h = new Harmony(Guid);
            if (Config.Bind("Diagnostics", "FreezeGuard", true, "Free picture buffers that an error while drawing left locked; without this the picture freezes after as many such errors as there are buffers. / Bildpuffer freigeben, die ein Fehler beim Zeichnen gesperrt zurückgelassen hat; sonst friert das Bild ein.").Value)
            {
                try { BufferGuard.Install(h); } catch (Exception e) { Log.LogError("FreezeGuard not available: " + e.Message); }
            }
            try { InputPart.Init(Config, Logger, h); } catch (Exception e) { Log.LogError("Input part not started: " + e); }
            try { SpeedPart.Init(Config, Logger, h); } catch (Exception e) { Log.LogError("Speed part not started: " + e); }
            Log.LogInfo("Speed & Input " + Version + " loaded.");
        }
    }
}
