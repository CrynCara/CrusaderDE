// Shield Escort (xCara) – portable shields (unit type 60) of an AI attack army escort its ranged troops.
// SHC DE 2.8.0.2 (build 24816905, CrusaderDE.dll SHA-256 FBCB9319…2831E2).
//
// The game: shields join the attack army through siege_machines (tent 194) and drive to the camp with the engines; after
// that they mostly stand still or follow their group, not the archers and crossbowmen.
// This mod (C#, APIShared simulation tick, every 20 ticks): for every AI player that is attacking (states 4–7) the ranged
// troops with an attack role (10–20) are collected by unit group. Every shield of that player is assigned to a group
// (evenly) and walks to a point "lead" tiles in front of the group's centre, towards the target keep; several shields of
// one group stand side by side.
// It only calls game functions: move 0x196280, leave group 0x123EA0, join group 0x11D370, back to defence 0x291F0.
// Per AI lord in the .lordjson next to "lord":   "shield_escort": { "enabled": 1, "lead": 3 }
using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace xCara.ShieldEscortDE
{
    [BepInPlugin(Guid, "Shield Escort", Version)]
    [BepInDependency("APIShared_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "xcara.schildgeleitde";
        public const string Version = "0.1.0";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled, LogDetails, RemoveFromGroup;
        internal static ConfigEntry<string> Mode, RangedTypes;
        internal static ConfigEntry<int> LeadTiles, Tolerance;
        private bool _done;

        private void Awake()
        {
            Log = Logger;
            var c = Config;
            Enabled = c.Bind("ShieldEscort", "Enabled", true, "Shields of AI attack armies escort the ranged troops (lordjson: shield_escort.enabled 0/1).");
            LeadTiles = c.Bind("ShieldEscort", "LeadTiles", 3, "The shield stands this many tiles in front of the centre of the ranged troops, towards the enemy keep (lordjson: shield_escort.lead).");
            Tolerance = c.Bind("ShieldEscort", "Tolerance", 2, "Send the shield again only when it is this many tiles away from its target point.");
            RemoveFromGroup = c.Bind("ShieldEscort", "RemoveFromGroup", false, "Take shields out of their AI group before the first order (in case the group calls them back). After the attack they join the castle defence.");
            Mode = c.Bind("ShieldEscort", "Mode", "Both", "Group: the shield only joins the group of its ranged troops (had no effect in tests). Move: the shield stays in its group and only gets move orders (overruled by the AI group in tests). Both (default): join the group and get its own move order.");
            RangedTypes = c.Bind("ShieldEscort", "RangedTypes", "22,23,70,72", "Unit types that get a shield escort (22 archer, 23 crossbowman, 70 Arabian bowman, 72 slinger).");
            LogDetails = c.Bind("General", "Log", true, "Write assignments and orders to the log (limited).");
            try { Lords.DataPath = UnityEngine.Application.persistentDataPath; } catch (Exception e) { Logger.LogWarning("persistentDataPath: " + e.Message); }

            new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 1200 && !_done; i++)
                {
                    IntPtr basis = Native.FindModule();
                    if (basis != IntPtr.Zero)
                    {
                        _done = true;
                        long b = basis.ToInt64();
                        Log.LogInfo($"CrusaderDE.dll found at 0x{b:X}");
                        // original, or redirected by another mod (jump at the start) – both can be called
                        byte[] start = Native.Read(b + Escort.F_MOVE, 8);
                        bool original = Native.Same(start, Native.Hex("48 89 5C 24 20 55 56 57"));
                        bool redirected = start[0] == 0xE9 || (start[0] == 0xFF && start[1] == 0x25) || (start[0] == 0x48 && start[1] == 0xB8);
                        Log.LogInfo($"Function 0x196280 (move unit): {Native.Text(start)} – {(original ? "original" : redirected ? "redirected by another mod, callable" : "unknown")}.");
                        if (!original && !redirected) { Log.LogWarning("Unknown bytes at 0x196280 – shield escort off."); return; }
                        Registry.Register("calls", new List<(long, int, int)> {
                            (Escort.F_MOVE, 1, Registry.CallOnly), (Escort.F_JOIN, 1, Registry.CallOnly), (Escort.F_LEAVE, 1, Registry.CallOnly), (Escort.F_DEFENDER, 1, Registry.CallOnly) });
                        SimTick.Register("shieldescort", Escort.Tick, b);
                        return;
                    }
                    System.Threading.Thread.Sleep(500);
                }
                if (!_done) Log.LogError("CrusaderDE.dll not found after 10 minutes – nothing applied.");
            }) { IsBackground = true, Name = Guid }.Start();
        }
    }
}
