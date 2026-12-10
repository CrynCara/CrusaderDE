// Ground rules for placing buildings on fertile ground (xCara Core), from the beehive rule of BienenstockDE 0.10.0.
//
// Vanilla checks "fertile ground" only for the farm mappers 70–73, fixed in the placement checker 0x77E60. A mod registers its
// own rule per mapper; Core checks it in the SE hook OnPlacementValidation (detour on 0x77E60): every tile of the footprint is
// grass (Foliage, OasisGrass or ThickFoliage), at least MinOasis of them oasis or thick grass. The checker runs for the player,
// free AI and AIV building alike, so the rule applies to everyone. It only blocks in addition: if the rule holds, Vanilla decides.
// Optional AI edge: so many tiles around the footprint must be free of buildings, farmland, fences, walls and raised ground.
// Anchor: the checker gets the corner of the footprint. Game relevant: same settings on every machine.
using System;
using System.Collections.Generic;
using System.Threading;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace xCara.Core
{
    public static class GroundRules
    {
        private const TileType Grass = TileType.Foliage | TileType.OasisGrass | TileType.ThickFoliage;
        private const TileType OasisThick = TileType.OasisGrass | TileType.ThickFoliage;
        private const TilePropertyFlag EdgeBlock = TilePropertyFlag.IsBuilding | TilePropertyFlag.IsFarm | TilePropertyFlag.IsFarmFence |
                                                   TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated;

        public sealed class Rule
        {
            public eMappers Mapper;
            public int Size, MinOasis, AiEdge;
            public long Checked, Blocked, EdgeBlocked;
            public volatile string Last = "";
            public string Id => $"{(int)Mapper}.{Size}.{MinOasis}.{AiEdge}";
        }

        private static readonly List<Rule> Rules = new List<Rule>();
        private static IDisposable _sub;

        // Recent checks (ring, the build preview under the mouse checks every frame too): "x,y ok=True/False".
        private static readonly string[] _history = new string[256];
        private static int _pos;
        public static bool Contains(string entry)
        {
            foreach (string v in _history) if (v == entry) return true;
            return false;
        }

        /// <summary>Awake: rule for a mapper (footprint size × size, minimum oasis/thick grass tiles, AI edge 0..3).</summary>
        public static Rule Register(eMappers mapper, int size, int minOasis, int aiEdge)
        {
            var r = new Rule
            {
                Mapper = mapper, Size = Math.Max(1, size),
                AiEdge = Math.Max(0, Math.Min(3, aiEdge)),
                MinOasis = Math.Max(0, Math.Min(size * size, minOasis)),
            };
            lock (Rules) { Rules.RemoveAll(x => x.Mapper == mapper); Rules.Add(r); }
            try
            {
                if (_sub == null) _sub = BuildingR3EventHooks.OnPlacementValidation.Observable.Subscribe(OnValidation);
                CorePlugin.Log.LogInfo($"Ground rule for mapper {(int)mapper}: all {r.Size * r.Size} tiles grass, at least {r.MinOasis} oasis/thick grass (player and AI)" +
                                       (r.AiEdge > 0 ? $", AI also {r.AiEdge} free tile(s) around." : ", no AI edge."));
            }
            catch (Exception e) { CorePlugin.Log.LogError("Ground rule NOT active (exception): " + e); }
            return r;
        }

        public static Rule Find(eMappers mapper) { lock (Rules) return Rules.Find(x => x.Mapper == mapper); }

        private static void OnValidation(BuildingPlacementValidationEventArgs e)
        {
            if (e.Phase != EventHookPhase.Pre) return;
            Rule r = Find(e.Mappers);
            if (r == null) return;
            try
            {
                Interlocked.Increment(ref r.Checked);
                bool ok = Check(r, e.TileX, e.TileY, out int grass, out int oasis, out int tiles);
                string edge = "";
                if (ok && r.AiEdge > 0 && GamePlayerManagerAPI.Instance.IsAIPlayer(e.PlayerId))
                {
                    int taken = EdgeTaken(r, e.TileX, e.TileY);
                    edge = $" edgeAi={taken}";
                    if (taken > 0) { ok = false; Interlocked.Increment(ref r.EdgeBlocked); }
                }
                r.Last = $"p{e.PlayerId} {e.TileX},{e.TileY} grass={grass}/{tiles} oasisThick={oasis}{edge} ok={ok}";
                _history[(Interlocked.Increment(ref _pos) & 0x7FFFFFFF) % _history.Length] = $"{e.TileX},{e.TileY} ok={ok}";
                if (ok) return;
                Interlocked.Increment(ref r.Blocked);
                e.CustomValidationRules = true;       // SE sets IsPlacementBlocked = ForceBlockPlacementState after the original
                e.ForceBlockPlacementState = true;
            }
            catch (Exception ex) { r.Last = "exception " + ex.GetType().Name; }
        }

        /// <summary>Rule for the footprint with corner (x0, y0). Tiles outside the map count as no grass.</summary>
        public static bool Check(Rule r, int x0, int y0, out int grass, out int oasis, out int tiles)
        {
            grass = oasis = 0;
            tiles = r.Size * r.Size;
            GameTileManagerAPI t = GameTileManagerAPI.Instance;
            for (int y = y0; y < y0 + r.Size; y++)
                for (int x = x0; x < x0 + r.Size; x++)
                {
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    TileType type = t.GetTileType(t.GetTileId(x, y));
                    if ((type & Grass) != 0) grass++;
                    if ((type & OasisThick) != 0) oasis++;
                }
            return grass == tiles && oasis >= r.MinOasis;
        }

        /// <summary>Taken tiles in the edge of width AiEdge around the footprint with corner (x0, y0). The map border does not count.</summary>
        public static int EdgeTaken(Rule r, int x0, int y0)
        {
            GameTileManagerAPI t = GameTileManagerAPI.Instance;
            int taken = 0, w = r.AiEdge;
            for (int y = y0 - w; y < y0 + r.Size + w; y++)
                for (int x = x0 - w; x < x0 + r.Size + w; x++)
                {
                    if (x >= x0 && x < x0 + r.Size && y >= y0 && y < y0 + r.Size) continue;
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    if ((t.GetTilePropertyFlag(t.GetTileId(x, y)) & EdgeBlock) != 0) taken++;
                }
            return taken;
        }
    }
}
