// Raid Siege Rams (xCara) – AI raid rams drive to the enemy like raid troops and batter buildings.
// SHC DE 2.8.0.2 (build 24816905, CrusaderDE.dll SHA-256 FBCB9319…2831E2).
// Only calls game functions (no patch): path search 0x0EF330, move 0x196280, spot next to a building 0x0DECE0. Details: Rams.cs.
// Needs raid rams with role 21 – Raid Tent Spawning Fix places the raid tents and gives rams from them that role.
// Per AI lord in the .lordjson next to "lord":   "raid_rams": { "enabled": 1 }
using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace xCara.RaidSiegeRamsDE
{
    [BepInPlugin(Guid, "Raid Siege Rams", Version)]
    [BepInDependency("APIShared_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("xcara.raidtentspawningfixde", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.raidsiegeramsde";
        public const string Version = "1.0.0";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled, LogDetails;
        private bool _done;

        private void Awake()
        {
            Log = Logger;
            Enabled = Config.Bind("RaidRams", "Enabled", true, "Raid rams (role 21) of AI lords drive to the enemy along reachable paths and attack buildings there (lordjson: raid_rams.enabled 0/1).");
            LogDetails = Config.Bind("General", "Log", true, "Write ram movements and attacks to the log.");
            try { Lords.DataPath = UnityEngine.Application.persistentDataPath; } catch (Exception e) { Logger.LogWarning("persistentDataPath: " + e.Message); }

            new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 1200 && !_done; i++)
                {
                    IntPtr b = Native.FindModule();
                    if (b != IntPtr.Zero)
                    {
                        _done = true;
                        Log.LogInfo($"CrusaderDE.dll found at 0x{b.ToInt64():X}");
                        try
                        {
                            Registry.Register("raidrams", new List<(long, int, int)> {
                                (0x0EF330, 1, Registry.CallOnly), (0x196280, 1, Registry.CallOnly), (0x0DECE0, 1, Registry.CallOnly) });
                            SimTick.Register("raidrams", Rams.Tick, b.ToInt64());
                        }
                        catch (Exception e) { Log.LogError(e.ToString()); }
                        return;
                    }
                    System.Threading.Thread.Sleep(500);
                }
                if (!_done) Log.LogError("CrusaderDE.dll not found after 10 minutes – nothing applied.");
            }) { IsBackground = true, Name = Guid }.Start();
        }
    }
}
