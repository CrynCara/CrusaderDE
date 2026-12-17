// Gemeinsame Anmeldung am APIShared-Simulationstakt (SimulationTickEvents.TryRegister per Reflexion, keine harte Abhängigkeit).
// Der Rückruf läuft synchron im Simulations-Thread des Spiels, nur während einer laufenden Mission.
using System;

namespace UcpDE
{
    internal static class SimTakt
    {
        internal static void Anmelden(string id, Action<int> rueckruf, string funktion)
        {
            new System.Threading.Thread(() =>
            {
                string grund = "APIShared not found";
                for (int i = 0; i < 600; i++)
                {
                    try
                    {
                        Type t = Type.GetType("APIShared.Simulation.SimulationTickEvents, APIShared");
                        var m = t?.GetMethod("TryRegister");
                        if (m != null)
                        {
                            var args = new object[] { "xcara.ucpde", id, rueckruf, null, 0 };
                            if ((bool)m.Invoke(null, args)) { Plugin.Log.LogInfo($"[{funktion}] simulation tick registered."); return; }
                            grund = args[3] as string;
                        }
                    }
                    catch (Exception e) { grund = e.InnerException?.Message ?? e.Message; }
                    System.Threading.Thread.Sleep(1000);
                }
                Plugin.Log.LogError($"[{funktion}] simulation tick not available ({grund}) – function stays off (vanilla).");
            }) { IsBackground = true, Name = "UcpDE-" + id }.Start();
        }
    }
}
