// Weaver status line (1.0.1): the building panel shows "Worker:" and the worker's action, which the game builds every frame in
// FatControler.addChimpActions from the engine's action of the tanner worker (TEXT_UNIT_ACTIONS[inchimp_n_text], for a weaver
// mostly "Waiting for cows"). A postfix replaces only line 2, and only when the open building is a tanner workshop marked as
// weaver and the game is in its "working" branch (worker present, not asleep, not turned off, no vacancy). Real tanners and every
// other building keep the game's text.
using System;
using System.Collections.Generic;
using APIShared.Presentation;
using CrusaderDE;
using HarmonyLib;
using xCara.Core;

namespace xCara.SheepAndCloth
{
    internal static class WeberStatusUi
    {
        private static bool _installed;
        internal static long Replaced;

        internal static void Install()
        {
            if (_installed) return;
            _installed = true;
            try
            {
                new Harmony(Plugin.Guid + ".weaver-status").Patch(AccessTools.Method(typeof(FatControler), "addChimpActions"),
                    postfix: new HarmonyMethod(typeof(WeberStatusUi), nameof(Postfix)));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Weaver status line not installed: " + e.Message); }
        }

        private static void Postfix(bool __result, EngineInterface.PlayState state, ref string line2)
        {
            try
            {
                if (!__result || state == null || !Weber.V.IsActive) return;
                if (state.building_type_sleeping != 0 || state.have_building_stats <= 0 || state.got_keep_access == 0
                    || state.turned_off > 0 || state.job_vacancies > 0 || state.working <= 0) return;
                if (!BuildingPanelSections.TryGetContext(out BuildingPanelContext c) || c == null) return;
                if (c.BuildingType != Weber.V.BaseType || !Weber.V.IsTagged(c.BuildingId, c.GlobalId)) return;
                Dictionary<int, string> keys = Weber.StatusKeys;
                string key = keys != null && keys.TryGetValue(c.BuildingId, out string k) ? k : "sheep.weaver.status.waiting_sheep";
                line2 = Texts.Get(key);
                Replaced++;
            }
            catch { }
        }
    }
}
