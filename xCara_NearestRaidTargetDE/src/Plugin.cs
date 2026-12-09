// Nearest Raid Target (xCara) – AI raid squads attack the nearest building instead of the first one in the building list.
// SHC DE 2.8.0.2 (build 24816905, CrusaderDE.dll SHA-256 FBCB9319…2831E2).
//
// The game (raid control 0x3E200, target choice 0x2C620): for cavalry and melee squads it rolls one of three building type
// priority tables and takes the FIRST building of the best type from the enemy's building list (order of construction).
// Distance plays no role. When the target is destroyed it chooses the same way again.
//
// This mod patches no game code. On the APIShared simulation tick it watches the target of every raid squad
// (group +0x64C building, +0x650 building id). When the game has just set a new target, the mod looks for the enemy
// building nearest to the squad's centre (mode SameType: only the same type, so the AI keeps its preference; mode All:
// any building in the list) and gives the same order the game gives (0x199C70, order 9 = attack building).
// Ranged and slave squads (groups 0xB5/0xB6) pick a random building without storing a target; they stay unchanged.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace xCara.NearestRaidTargetDE
{
    [BepInPlugin(Guid, "Nearest Raid Target", Version)]
    [BepInDependency("APIShared_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "xcara.raubzielde";
        public const string Version = "0.2.0";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled, LogDetails;
        internal static ConfigEntry<string> Mode, OnlyFor;
        internal static ConfigEntry<int> MaxChecks;

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);

        private void Awake()
        {
            Log = Logger;
            Enabled = Config.Bind("General", "Enabled", true, "Raid squads attack the nearest building.");
            Mode = Config.Bind("General", "Mode", "SameType",
                "SameType: nearest building of the type the AI chose (the AI keeps its preferences). All: nearest building of any type.");
            OnlyFor = Config.Bind("General", "OnlyFor", "",
                "Empty = all AI lords. Otherwise custom AI lord names (as in the CustomLords folder), separated by ; – only their raid squads are redirected.");
            MaxChecks = Config.Bind("General", "MaxChecks", 12, "This many of the nearest buildings are checked for reachability (0x0DECE0); if none is reachable, the game's target stays.");
            LogDetails = Config.Bind("General", "Log", true, "Write redirections to the log (limited).");
            if (!Enabled.Value) { Log.LogInfo("Off (config)."); return; }

            new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 1200; i++)
                {
                    IntPtr b = GetModuleHandleW("CrusaderDE.dll");
                    if (b != IntPtr.Zero)
                    {
                        Log.LogInfo($"CrusaderDE.dll found at 0x{b.ToInt64():X}");
                        if (!Raid.Check(b.ToInt64())) return;
                        Registry.Register("calls", new List<(long, int, int)> { (Raid.F_ORDER, 1, Registry.CallOnly), (Raid.F_CHOOSE, 1, Registry.Observe), (Raid.F_AT_BUILDING, 1, Registry.CallOnly) });
                        SimTick.Register(Raid.Tick, b.ToInt64());
                        return;
                    }
                    System.Threading.Thread.Sleep(500);
                }
                Log.LogError("CrusaderDE.dll not found after 10 minutes – nothing applied.");
            }) { IsBackground = true, Name = Guid }.Start();
        }
    }
}
