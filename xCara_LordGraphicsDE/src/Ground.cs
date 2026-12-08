// APIShared draws the ground around buildings (package.json ownerRadius) but does not redraw tiles that are already on
// screen. When the area around the AI buildings has grown noticeably, the plugin rebuilds the view once
// (GameMap.setMapRotation with the same direction and force); refreshing single tiles is not enough.
using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Presentation;
using SHCDESE.API;
using UnityEngine;

namespace xCara.LordGraphicsDE
{
    internal static class Ground
    {
        private const int Radius = 10, MapWidth = 800, ThresholdTiles = 400;
        private const float CheckEvery = 3f, LeadTime = 6f, MinimumGap = 60f;
        private static HashSet<int> _drawn = new HashSet<int>();
        private static IUiFrameWorkRegistration _tick;
        private static float _next, _earliest, _due;
        private static int _errors;

        internal static void Register()
        {
            ApiShared.ForMod(Plugin.Guid).WhenReady(api =>
            {
                if (!api.Ui.TryRegisterBeforeRender("lordgraphics-ground", Tick, out _tick, out string reason))
                    Plugin.Log.LogWarning("Ground will not be redrawn: " + reason);
                else
                    _tick.SetContinuous(true);
            });
        }

        private static void Tick()
        {
            try
            {
                if (GameMap.instance == null || Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + CheckEvery;
                var now = Area();
                if (now.Count == 0) { _drawn.Clear(); _earliest = _due = 0f; return; }
                int added = 0;
                foreach (int tile in now) if (!_drawn.Contains(tile)) added++;
                if (added < ThresholdTiles || Time.unscaledTime < _earliest) return;
                // APIShared needs a moment for its owner map: rebuild only after a lead time.
                if (_due == 0f) { _due = Time.unscaledTime + LeadTime; return; }
                if (Time.unscaledTime < _due) return;
                _due = 0f;
                GameMap.instance.setMapRotation(GameMap.instance.CurrentRotation(), -1, -1, true);
                _drawn = now;
                _earliest = Time.unscaledTime + MinimumGap;
                Plugin.Log.LogInfo($"Ground: view rebuilt ({added} new tiles around AI buildings).");
            }
            catch (Exception e)
            {
                if (_errors++ < 5) Plugin.Log.LogWarning("Ground: " + e.Message);
            }
        }

        private static HashSet<int> Area()
        {
            var buildings = GameBuildingManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var tiles = new HashSet<int>();
            foreach (int id in buildings.GetAllAliveBuildings())
            {
                int player = buildings.GetOwner(id);
                if (player <= 0 || !players.IsAIPlayer(player)) continue;
                var a = buildings.GetBeginPosition(id);
                var b = buildings.GetEndPosition(id);
                int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
                if (x1 - x0 > 40 || y1 - y0 > 40) continue;
                for (int y = Math.Max(0, y0 - Radius); y <= Math.Min(MapWidth - 1, y1 + Radius); y++)
                    for (int x = Math.Max(0, x0 - Radius); x <= Math.Min(MapWidth - 1, x1 + Radius); x++)
                        tiles.Add(y * MapWidth + x);
            }
            return tiles;
        }
    }
}
