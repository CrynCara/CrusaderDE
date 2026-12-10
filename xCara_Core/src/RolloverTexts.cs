// Own texts in the build-menu tooltip and the placement rollover (xCara Core, xCara 08.12.2026).
//
// Variants (and the candle maker) use the build command of their template, so the game shows the template's tooltip when
// the mouse is on their button ("Macht aus Hopfen Bier", consumes hops, produces ale) and the template's name while placing
// ("Gerberei 10 (0)"). HUD_Main.UpdateRollover writes MainViewModel.RollOverText (name line with costs) and, for a hovered
// building button, RolloverBuilding_TooltipTitle/Body and the consumes/produces images (CreateBuildingTooltip, cached per
// building type in lastBuildingTooltipType). A postfix replaces these while a registered entry is active (its button under the
// mouse, or its placement mode) and resets the cache so the template's own button gets its Vanilla tooltip again.
// Presentation only, Unity thread.
using System;
using System.Collections.Generic;
using CrusaderDE;
using HarmonyLib;
using Noesis;

namespace xCara.Core
{
    public static class RolloverTexts
    {
        public sealed class Entry
        {
            public string Name;
            public Func<bool> Hovered = () => false, Placing = () => false;
            public Func<string> Title, Body;
            /// <summary>PNG file bases (without .png) of the goods symbols; null = none.</summary>
            public string Consumes, Consumes2, Produces, Produces2;
        }

        private static readonly List<Entry> Entries = new List<Entry>();
        private static bool _installed;
        private static readonly AccessTools.FieldRef<HUD_Main, int> LastTooltip = AccessTools.FieldRefAccess<HUD_Main, int>("lastBuildingTooltipType");
        private static Entry _shown;
        public static volatile string LastApplied = "";

        public static void Register(Entry e)
        {
            lock (Entries) Entries.Add(e);
            if (_installed) return;
            _installed = true;
            try
            {
                new Harmony(CorePlugin.Guid + ".rollover").Patch(AccessTools.Method(typeof(HUD_Main), nameof(HUD_Main.UpdateRollover)),
                    postfix: new HarmonyMethod(typeof(RolloverTexts), nameof(Postfix)));
            }
            catch (Exception ex) { CorePlugin.Log.LogError("Rollover texts: hook failed – the template's texts stay: " + ex); }
        }

        private static void Postfix(HUD_Main __instance)
        {
            try
            {
                MainViewModel vm = MainViewModel.Instance;
                if (vm == null) return;
                Entry hovered = null, placing = null;
                lock (Entries)
                    foreach (Entry e in Entries)
                    {
                        if (hovered == null && Safe(e.Hovered)) hovered = e;
                        if (placing == null && Safe(e.Placing)) placing = e;
                    }
                Entry active = hovered ?? placing;
                if (active == null)
                {
                    if (_shown != null) { LastTooltip(__instance) = -1; _shown = null; }   // template button: rebuild its Vanilla tooltip
                    return;
                }
                string title = active.Title?.Invoke() ?? "";
                if (!string.IsNullOrEmpty(vm.RollOverText) && title.Length > 0) vm.RollOverText = "  " + title;
                if (hovered != null)
                {
                    vm.RolloverBuilding_TooltipTitle = title;
                    vm.RolloverBuilding_TooltipBody = active.Body?.Invoke() ?? "";
                    vm.RolloverBuilding_ConsumesImage = Img(active.Consumes);
                    vm.RolloverBuilding_ConsumesImage2 = Img(active.Consumes2);
                    vm.RolloverBuilding_ProducesImage = Img(active.Produces);
                    vm.RolloverBuilding_ProducesImage2 = Img(active.Produces2);
                    vm.RolloverBuilding_TooltipConsumesVis = active.Consumes != null;
                    vm.RolloverBuilding_TooltipProducesVis = active.Produces != null;
                    LastTooltip(__instance) = -1;   // next Vanilla hover recomputes
                }
                _shown = active;
                LastApplied = active.Name + (hovered != null ? " (hover)" : " (placing)");
            }
            catch { /* never break the HUD */ }
        }

        private static bool Safe(Func<bool> f) { try { return f(); } catch { return false; } }
        private static ImageSource Img(string file) => file == null ? null : UiImages.Load(file);
    }
}
