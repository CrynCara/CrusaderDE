// The APIShared scheduler owns the clock, reader recovery and input queue.
using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.102.6")]
    [BepInPlugin(Guid, "Speed & Input", Version)]
    [BepInIncompatibility("xcara.truegamespeedde")]
    [BepInIncompatibility("xcara.responsiveinputde")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.speedandinputde";
        public const string Version = "0.6.0";
        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            var h = new Harmony(Guid);
            try { InputPart.Init(Config, Logger); } catch (Exception e) { Log.LogError("Input part not started: " + e); }
            try { SpeedPart.Init(Config, Logger, h); } catch (Exception e) { Log.LogError("Speed part not started: " + e); }
            Log.LogInfo("Speed & Input " + Version + " loaded.");
        }
    }
}
