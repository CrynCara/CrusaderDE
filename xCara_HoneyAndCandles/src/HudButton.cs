// Hooks the XAML-added "ButtonBuildBeeHive" into Vanilla's build-menu bookkeeping (managed, Harmony).
//
// HUD_Main keeps two private arrays:
//   Button[588] buildButtons  – indexed by icon number, filled by FindName in the constructor.
//   int[23,17] BuildIconLists – per build screen the icon numbers shown there (0 terminates a row).
// SetupNewBuildScreen walks BuildIconLists: buttons of the active screen get IsEnabled = CanPlaceMapper
// (→ IsMapperAvailable(323)) and a margin from getMargin(); all others are disabled/hidden.
// We register our button as icon 411 (ICON_BLD_BEE_HIVE, unused by Vanilla) in the first free slot of
// the configured screen row, so it behaves like every Vanilla build button.
//
// getMargin(): MAPPER_BEE_HIVE has no entry in the native mapper-coordinate table (RVA 0x311000 list),
// so Vanilla would fall back to Thickness(0,0,0,0). The postfix returns the configured position instead.
// Farm page (row 3): Vanilla fills it with five ~72-unit buttons at native x ~40/129/219/302/385; the visible
// part of BuildMenuGrid ends at x 474 (parent clip), 474..496 lies under the red key/scroll bar. A sixth
// button only fits if the five move to 78-unit slots (4/82/160/238/316); the beehive then sits at 394.
// Only the x of those five buttons changes, and only while our button is wired into row 3.
using System;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class HudButton
    {
        internal const string ButtonName = "ButtonBuildBeeHive";
        internal const string CommandParameter = "STRUCT_BEE_HIVE";
        internal const int IconNumber = 411; // ICON_BLD_BEE_HIVE

        /// <summary>Set by the plugin once the native patches are active; until then nothing is wired.</summary>
        internal static volatile bool Active;
        internal static int ScreenRow = 3;      // 3 = Farmen
        internal static float MarginX = 394f, MarginY = 12f;
        internal static bool RelayoutFarms = true;

        // x slots for the vanilla farm buttons when the beehive is the sixth button (see header).
        private static readonly System.Collections.Generic.Dictionary<string, float> FarmSlots =
            new System.Collections.Generic.Dictionary<string, float>
            {
                { "STRUCT_HUNTERS_HUT", 4f }, { "STRUCT_CATTLEFARM", 82f }, { "STRUCT_APPLEFARM", 160f },
                { "STRUCT_WHEATFARM", 238f }, { "STRUCT_HOPSFARM", 316f },
            };
        private static volatile bool wiredRow3;

        private static readonly AccessTools.FieldRef<HUD_Main, Button[]> BuildButtons =
            AccessTools.FieldRefAccess<HUD_Main, Button[]>("buildButtons");
        private static readonly AccessTools.FieldRef<HUD_Main, int[,]> BuildIconLists =
            AccessTools.FieldRefAccess<HUD_Main, int[,]>("BuildIconLists");

        private static HUD_Main wiredInstance;
        private static bool reportedMissing;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(HUD_Main), nameof(HUD_Main.SetupNewBuildScreen)),
                prefix: new HarmonyMethod(typeof(HudButton), nameof(SetupNewBuildScreenPrefix)));
            harmony.Patch(AccessTools.Method(typeof(HUD_Main), nameof(HUD_Main.getMargin)),
                postfix: new HarmonyMethod(typeof(HudButton), nameof(GetMarginPostfix)));
        }

        // Runs before every SetupNewBuildScreen; wiring happens once per HUD_Main instance.
        private static void SetupNewBuildScreenPrefix(HUD_Main __instance)
        {
            if (!Active || __instance == null || ReferenceEquals(wiredInstance, __instance)) return;
            try { Wire(__instance); }
            catch (Exception e) { Plugin.Log.LogError("Bienenstock-Knopf konnte nicht eingebunden werden: " + e); }
            wiredInstance = __instance; // also on failure: do not retry on every menu switch
        }

        private static void Wire(HUD_Main hud)
        {
            var button = hud.FindName(ButtonName) as Button;
            if (button == null)
            {
                if (!reportedMissing)
                    Plugin.Log.LogWarning($"Knopf '{ButtonName}' nicht im HUD gefunden – wurde der XAML-Patch (Patches\\Assets\\GUI\\XAMLResources\\HUD_Main.xaml) vom Script Extender angewendet?");
                reportedMissing = true;
                return;
            }

            try { button.Tag = Texts.Get("honey.hive.title"); } catch { }   // hover tooltip title
            Button[] buttons = BuildButtons(hud);
            int[,] lists = BuildIconLists(hud);
            if (buttons == null || lists == null || IconNumber >= buttons.Length)
            {
                Plugin.Log.LogWarning("HUD_Main-Felder buildButtons/BuildIconLists nicht wie erwartet – Knopf bleibt verborgen.");
                return;
            }
            if (buttons[IconNumber] != null && !ReferenceEquals(buttons[IconNumber], button))
            {
                Plugin.Log.LogWarning($"buildButtons[{IconNumber}] ist bereits belegt – Knopf bleibt verborgen.");
                return;
            }
            int row = ScreenRow;
            if (row < 0 || row >= lists.GetLength(0))
            {
                Plugin.Log.LogWarning($"Baumenü-Zeile {row} ungültig – Knopf bleibt verborgen.");
                return;
            }

            int slot = -1;
            for (int j = 0; j < lists.GetLength(1); j++)
            {
                if (lists[row, j] == IconNumber) { slot = j; break; }   // already present (same instance re-wired)
                if (lists[row, j] <= 0) { slot = j; break; }            // first free slot terminates the row
            }
            if (slot < 0)
            {
                Plugin.Log.LogWarning($"Baumenü-Zeile {row} ist voll – Knopf bleibt verborgen.");
                return;
            }

            buttons[IconNumber] = button;
            lists[row, slot] = IconNumber;
            wiredRow3 = row == 3;
            Plugin.Log.LogInfo($"Bienenstock-Knopf eingebunden: Baumenü-Zeile {row}, Platz {slot}, Icon {IconNumber}, Position ({MarginX}, {MarginY}).");
        }

        private static void GetMarginPostfix(string commandParam, ref Thickness __result)
        {
            if (!Active) return;
            if (commandParam == CommandParameter)
                __result = new Thickness(MarginX, MarginY, 0f, 0f);
            else if (wiredRow3 && RelayoutFarms && commandParam != null && FarmSlots.TryGetValue(commandParam, out float x))
                __result = new Thickness(x, __result.Top, __result.Right, __result.Bottom);
        }
    }
}
