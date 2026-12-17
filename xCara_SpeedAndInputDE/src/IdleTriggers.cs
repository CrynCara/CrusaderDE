using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;

namespace xCara.SpeedAndInputDE
{
    /// <summary>
    /// Script Extender trigger zones (SHCDESE.API.GameTriggerManager.Update). On every simulation step it allocates a HashSet and
    /// goes through all units of the map against a 40×40 grid of trigger zones, then through all zones for exit events. Without
    /// any zone (skirmish, most scenarios) the whole pass finds nothing, but it still costs about 5–6 % of the simulation thread
    /// on a large map with 1,200–2,600 units (step profile at speed 1200). With no zone registered the pass is skipped; the
    /// result is identical, as every grid cell and the zone list are empty then. As soon as a mod adds a zone it runs as before.
    /// Reflection only: no compile-time dependency on the Script Extender; if the method or field is missing nothing is patched.
    /// </summary>
    internal static class IdleTriggers
    {
        internal static bool On = true;
        public static long Skipped, Ran;
        private static FieldInfo _zones;

        internal static void Install(Harmony h)
        {
            try
            {
                var t = AccessTools.TypeByName("SHCDESE.API.GameTriggerManager");
                var m = t == null ? null : AccessTools.Method(t, "Update", Type.EmptyTypes);
                _zones = t == null ? null : AccessTools.Field(t, "_allTriggers");
                if (m == null || _zones == null || !typeof(ICollection).IsAssignableFrom(_zones.FieldType))
                {
                    SpeedPart.Log.LogInfo(SpeedPart.P + "SkipIdleTriggerScan: Script Extender trigger manager not found - nothing patched.");
                    return;
                }
                h.Patch(m, prefix: new HarmonyMethod(typeof(IdleTriggers), nameof(Prefix)) { priority = Priority.First });
                SpeedPart.Log.LogInfo(SpeedPart.P + "SkipIdleTriggerScan: trigger pass is skipped while no zone exists.");
            }
            catch (Exception e) { SpeedPart.Log.LogWarning(SpeedPart.P + "SkipIdleTriggerScan: " + e.Message + " - nothing patched."); }
        }

        private static bool Prefix(object __instance)
        {
            if (On && ((ICollection)_zones.GetValue(__instance)).Count == 0) { Skipped++; return false; }
            Ran++;
            return true;
        }
    }
}
