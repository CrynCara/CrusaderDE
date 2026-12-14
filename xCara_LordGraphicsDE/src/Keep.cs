// Units on the wooden keep stand too low: the roof of the Stronghold keep is higher than the Crusader one (tile_castle 735-742:
// wall pieces 224 instead of 183 px), but the standing height of units comes from the game's height grid.
// Display only: when a unit is drawn (GameMap.addUpdateChimp) on a tile of a keep whose owner has the Stronghold graphics
// (Palisade.AllowedFor, so lords with their own walls are left out), its height is raised by a fixed amount. Game state and
// lines of sight are not touched. Parameters are bound by name (_objectID, heightAboveGround, nexthi; height in tiles = px / 32).
using System;
using System.Reflection;
using APIShared;
using BepInEx.Configuration;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace xCara.LordGraphicsDE
{
    internal static unsafe class Keep
    {
        private static float _raise;
        private static int _errors;

        internal static void Register(ConfigFile config)
        {
            int px = config.Bind("Castle", "KeepUnitHeight", 41,
                "Raise units on the wooden keep by this many pixels (41 = wall height difference; 0 = off). The Crusader keep is not touched.").Value;
            if (px == 0) return;
            _raise = px / 32f;
            try
            {
                MethodBase target = AccessTools.Method(typeof(GameMap), "addUpdateChimp");
                new Harmony(Plugin.Guid + ".keep").Patch(target, prefix: new HarmonyMethod(typeof(Keep), nameof(Before)));
                Plugin.Log.LogInfo("Keep unit height active: +" + px + " px.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Keep unit height off: " + e.Message); }
        }

        // addUpdateChimp(int _objectID, int x, int y, int tile_x, int tile_y, float heightAboveGround, ..., float nexthi, ...):
        // nexthi is the height at the target of the in-between movement.
        private static void Before(int _objectID, ref float heightAboveGround, ref float nexthi)
        {
            try
            {
                if (!UnitAccess.TryGetById(_objectID, out GameUnit* unit, out _) || unit == null) return;
                int tx = unit->r_CurrentTilePositionX, ty = unit->r_CurrentTilePositionY;
                var tm = GameTileManagerAPI.Instance;
                int tile = tm.GetTileId(tx, ty);
                if (!tm.IsValidTileId(tile)) return;
                ushort id = tm.GetTileBuildingId(tile);
                if (id == 0 || !BuildingAccess.TryGetById(id, out GameBuilding* building, out _) || building == null) return;
                var type = building->r_BuildingType;
                if (type < eStructs.STRUCT_KEEP_ONE || type > eStructs.STRUCT_KEEP_FIVE) return;
                if (!Palisade.AllowedFor(tx, ty)) return;
                heightAboveGround += _raise;
                nexthi += _raise;
            }
            catch (Exception e) { if (_errors++ < 3) Plugin.Log.LogWarning("Keep: " + e.Message); }
        }
    }
}
