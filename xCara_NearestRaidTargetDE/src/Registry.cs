// Registration in APIShared's NativeSiteRegistry (only CallOnly/Observe – this mod writes no game code) and on the
// APIShared simulation tick, both by reflection (no hard dependency).
using System;
using System.Collections.Generic;

namespace xCara.NearestRaidTargetDE
{
    internal static class Registry
    {
        internal const int Exclusive = 0, CallOnly = 2, Observe = 3;   // APIShared NativeSiteMode

        internal static void Register(string name, List<(long Rva, int Length, int Mode)> spans)
        {
            try
            {
                Type reg = Type.GetType("APIShared.NativeSites.NativeSiteRegistry, APIShared");
                Type spanType = Type.GetType("APIShared.NativeSites.NativeSiteSpan, APIShared");
                Type modeType = Type.GetType("APIShared.NativeSites.NativeSiteMode, APIShared");
                var register = reg?.GetMethod("Register", new[] { typeof(string), typeof(string), typeof(IReadOnlyList<>).MakeGenericType(spanType) });
                if (register == null) { Plugin.Log.LogInfo("NativeSiteRegistry not available – not registered."); return; }
                Array arr = Array.CreateInstance(spanType, spans.Count);
                for (int i = 0; i < spans.Count; i++)
                    arr.SetValue(Activator.CreateInstance(spanType, (int)spans[i].Rva, spans[i].Length, Enum.ToObject(modeType, spans[i].Mode), null), i);
                object res = register.Invoke(null, new object[] { Plugin.Guid, name, arr });
                Plugin.Log.LogInfo($"[{name}] NativeSiteRegistry: {res.GetType().GetProperty("Status").GetValue(res)}");
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[{name}] registration failed: {e.InnerException?.Message ?? e.Message}"); }
        }
    }

    internal static class SimTick
    {
        internal static void Register(Action<long, int> tick, long baseAdr)
        {
            Action<int> callback = t => tick(baseAdr, t);
            string reason = "APIShared not found";
            for (int i = 0; i < 600; i++)
            {
                try
                {
                    var m = Type.GetType("APIShared.Simulation.SimulationTickEvents, APIShared")?.GetMethod("TryRegister");
                    if (m != null)
                    {
                        var args = new object[] { Plugin.Guid, "raidtarget", callback, null, 0 };
                        if ((bool)m.Invoke(null, args)) { Plugin.Log.LogInfo("Simulation tick registered."); return; }
                        reason = args[3] as string;
                    }
                }
                catch (Exception e) { reason = e.InnerException?.Message ?? e.Message; }
                System.Threading.Thread.Sleep(1000);
            }
            Plugin.Log.LogError($"Simulation tick not available ({reason}) – raid targets stay unchanged.");
        }
    }
}
