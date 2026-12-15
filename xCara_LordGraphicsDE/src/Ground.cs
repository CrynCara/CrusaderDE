// Stronghold land for European lords (AI and human players, see Culture.cs) with a soft transition to the desert.
// One step per tile: 0 = desert (vanilla), 1..6 = blend tiles, 7 = full Stronghold land. Every step is its own APIShared
// lord variant package; its owner resolver returns the player only on tiles of that step. Fertile tiles and their edge
// have their own packages per step (F = strong green, M = half green, half hay); the rest of the grassland is dry hay.
// Whole map (default): every tile belongs to the nearest keep, the territories of European lords become Stronghold land
// with the border halfway between the keeps. This is computed once per game from the places of the lords; later buildings and
// defeated players change nothing. Otherwise only the area around their buildings, which follows new buildings.
// APIShared does not redraw tiles that are already drawn: when the map changes noticeably the view is rebuilt once
// (GameMap.setMapRotation with the same direction and force). Display only, the game state is not touched.
using System;
using System.Collections.Generic;
using System.IO;
using APIShared;
using APIShared.Presentation;
using SHCDESE.API;
using UnityEngine;

namespace xCara.LordGraphicsDE
{
    internal static class Ground
    {
        private const int Width = 800, Steps = 7, Reach = 27, ThresholdTiles = 250;
        private const float FullUpTo = 7f, StepWidth = 2.1f;        // grass up to ~7 tiles from a building, desert from ~22
        private const float CheckEvery = 3f, MinimumGap = 60f;
        // group -> GM file; picture number in the atlas = picture slot
        private static readonly Dictionary<string, int> Gm = new Dictionary<string, int>
            { { "tile_land8", 2 }, { "tile_land3", 12 }, { "tile_land_macros", 55 }, { "tile_land_and_stones", 60 },
              { "tile_rocks8", 56 }, { "tile_cliffs", 9 } };
        // Side faces of raised tiles: APIShared resolves no area owner for chevrons, so an own registration.
        private const int HardFrom = 3, SideOrder = 95, SideFile = 3, CliffFile = 9;
        private static readonly Dictionary<string, int> GmSides = new Dictionary<string, int> { { "tile_chevrons", SideFile } };
        private static readonly Dictionary<(int, int), Sprite>[] Sides = new Dictionary<(int, int), Sprite>[Steps + 1];

        // Painting reads, the tick swaps the whole array: byte = step << 4 | player (both on the Unity thread).
        private static byte[] _map = new byte[Width * Width];
        private static bool _empty = true;
        private static float[] _european, _others;
        private static byte[] _owner;
        private static float[] _wave;
        private static IUiFrameWorkRegistration _tick;
        private static float _next, _earliest;
        private static int _errors, _state;
        private static bool _sidesOn;

        internal static bool WholeMap = true;
        private const float BorderWidth = 3f, Grace = 12f;         // Grace: seconds in which a missing keep or lord is waited for / added
        private static int _session;                                // last Culture.Session seen
        private static bool _done;
        private static int _keeps;
        private static float _graceUntil, _waitUntil;
        private static readonly int[] _keepX = new int[9], _keepY = new int[9];
        private static readonly bool[] _hasKeep = new bool[9], _keepEuropean = new bool[9];

        // Ground class per tile: 2 = fertile (oasis grass 0x10 or thick grass 0x80, the bits of the game's farm rule) -> packages
        // GroundF_1..7, strong green; 1 = edge (thin grass 0x01, or next to a fertile tile) -> GroundM_1..7, patchy half green,
        // half hay, so that the green fades out like the map's own grass border; 0 = other grassland (hay). Without F/M atlases
        // the plain packages draw everything.
        private static byte[] _fertile = new byte[Width * Width], _fertileNext = new byte[Width * Width];
        private static bool _withFertile;
        private const byte FertileBits = 0x10 | 0x80;

        /// <summary>Step 0 (desert) to 7 (full Stronghold land) of the game tile.</summary>
        internal static int Step(int x, int y) =>
            _empty || (uint)x >= Width || (uint)y >= Width ? 0 : _map[y * Width + x] >> 4;

        internal static void Register(string folder, bool sides)
        {
            var selector = new LordVariantSelector(lordGraphicsTypes: Culture.Types, cultures: new[] { LordCulture.European }, includeHumans: true);
            int ok = 0, okFertile = 0;
            Dictionary<(int, int), Sprite> hard = null;
            for (int step = Steps; step >= 1; step--)
            {
                int s = step;
                var images = Load(Path.Combine(folder, s.ToString()), Gm);
                Sides[s] = Load(Path.Combine(folder, s.ToString()), GmSides);
                if (s == Steps)
                {
                    // rocks, cliffs and grass with stones cannot be blended: from step HardFrom on as in the full step
                    hard = new Dictionary<(int, int), Sprite>();
                    foreach (var b in images)
                        if (b.Key.Item1 == Gm["tile_land3"] ? b.Key.Item2 <= 96 : b.Key.Item1 != Gm["tile_land8"] && b.Key.Item1 != Gm["tile_land_macros"])
                            hard[b.Key] = b.Value;
                }
                else if (s >= HardFrom && hard != null)
                    foreach (var b in hard) images[b.Key] = b.Value;
                if (s >= HardFrom && hard != null)
                    foreach (var b in hard) if (b.Key.Item1 == CliffFile) Sides[s][b.Key] = b.Value;
                // full step first: it also applies to tiles with an owner of their own (courtyard, building ground)
                var package = new LordVariantPackage("Ground_" + s, selector, images, null, 0, s == Steps ? 0 : 20 - s, false,
                    (x, y) => Owner(s, x, y, 0));
                if (LordGraphicVariants.TryRegister(Plugin.Guid, package, out string reason)) ok++;
                else Plugin.Log.LogWarning("Ground: step " + s + " not registered: " + reason);
                // fertile land and its edge: the same rocks and stones, own grass
                for (int kind = 2; kind >= 1; kind--)
                {
                    int k = kind;
                    var grass = Load(Path.Combine(folder, (k == 2 ? "F" : "M") + s), Gm);
                    if (grass.Count == 0) continue;
                    var imagesK = new Dictionary<(int, int), Sprite>(images);
                    foreach (var b in grass) imagesK[b.Key] = b.Value;
                    var packageK = new LordVariantPackage((k == 2 ? "GroundF_" : "GroundM_") + s, selector, imagesK, null, 0, s == Steps ? 0 : 20 - s, false,
                        (x, y) => Owner(s, x, y, k));
                    if (LordGraphicVariants.TryRegister(Plugin.Guid, packageK, out string reasonK)) okFertile++;
                    else Plugin.Log.LogWarning("Ground: step " + s + (k == 2 ? " fertile" : " edge") + " not registered: " + reasonK);
                }
            }
            _withFertile = okFertile == 2 * Steps;
            Plugin.Log.LogInfo($"Ground: {ok} of {Steps} steps registered, fertile land {(_withFertile ? "own green" : "like the other grassland")} ({okFertile}).");
            if (ok == 0) return;
            if (sides)
            {
                int n = 0;
                for (int s = 1; s <= Steps; s++) n += Sides[s].Count;
                if (n > 0 && !PaintEvents.TryRegisterChevron(Plugin.Guid, "ground-sides", OnSide, out string why, SideOrder,
                        new[] { SideFile, CliffFile }))
                    Plugin.Log.LogWarning("Ground: side faces not registered: " + why);
                else Plugin.Log.LogInfo($"Ground: side faces registered, {n} images.");
                _sidesOn = n > 0;
            }
            _wave = BuildWave();
            ApiShared.ForMod(Plugin.Guid).WhenReady(api =>
            {
                if (!api.Ui.TryRegisterBeforeRender("lordgraphics-ground", Tick, out _tick, out string reason))
                    Plugin.Log.LogWarning("Ground will not be drawn: " + reason);
                else
                    _tick.SetContinuous(true);
            });
        }

        private static void OnSide(ref ChevronPaint paint)
        {
            if (_empty || paint.IsClaimed) return;
            GameMapTile tile = paint.Tile;
            if (tile is null) return;
            int step = Step(tile.gameMapX, tile.gameMapY);
            if (step > 0 && Sides[step].TryGetValue((paint.File, paint.Image), out Sprite image)) paint.TryReplace(image);
        }

        // The game asks for a side face again only when its file or image changes: make it forget them before a rebuild.
        private static void ForgetSides()
        {
            GameMap map = GameMap.instance;
            int n = GameMap.tilemapSize;
            for (int y = 0; y <= n; y++)
                for (int x = 0; x <= n; x++)
                {
                    GameMapTile t = map.getMapTile(x, y);
                    if (t != null && t.lastChevronFile != -1) { t.lastChevronFile = -1; t.chevronChanged = true; }
                }
        }

        private static int Owner(int step, int x, int y, int kind)
        {
            if ((uint)x >= Width || (uint)y >= Width) return 0;
            int k = y * Width + x, v = _map[k];
            if (v >> 4 != step) return 0;
            if (_withFertile && _fertile[k] != kind) return 0;
            return v & 15;
        }

        private static void Tick()
        {
            try
            {
                if (GameMap.instance == null || Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + CheckEvery;
                if (_session != Culture.Session) { _session = Culture.Session; _done = false; _keeps = 0; _waitUntil = 0f; _state = 0; _earliest = 0f; }
                if (_done && Culture.EventsOn) return;
                int state = Culture.EventsOn && !Culture.InGame ? 0 : BuildingState();
                if (state == 0)
                {
                    _done = false; _keeps = 0; _waitUntil = 0f;
                    if (!Culture.EventsOn) Culture.Forget();
                    if (!_empty) { _map = new byte[Width * Width]; _empty = true; Minimap.Clear(); }
                    _earliest = 0f;
                    _state = 0;
                    return;
                }
                int keeps = 0;
                bool localMissing = false;
                if (_keeps == 0 || WholeMap && !_done) keeps = Keeps(out localMissing);
                // The lord of a human player appears a little after the AI castles: wait for him, so the land is computed only once.
                if (_keeps == 0 && localMissing)
                {
                    if (_waitUntil == 0f) _waitUntil = Time.unscaledTime + Grace;
                    if (Time.unscaledTime < _waitUntil) { _next = Time.unscaledTime + .5f; return; }
                }
                if (WholeMap)
                {
                    if (_done) return;
                    if (_keeps > 0 && Time.unscaledTime > _graceUntil && !localMissing) { _done = true; return; }
                    if (keeps <= _keeps) return;
                    if (_keeps == 0) _graceUntil = Time.unscaledTime + Grace;
                    _keeps = keeps;
                }
                // The map costs some milliseconds: compute only when buildings changed and a rebuild is allowed.
                else if (state == _state || Time.unscaledTime < _earliest) return;
                else if (_keeps == 0) _keeps = Math.Max(1, keeps);
                _state = state;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var next = Compute();
                int changed = 0;
                for (int k = 0; k < next.Length; k++) if (next[k] != _map[k]) changed++;
                double ms = clock.Elapsed.TotalMilliseconds;
                if (changed < (WholeMap ? 1 : ThresholdTiles)) { _earliest = Time.unscaledTime + 10f; return; }
                _map = next;
                var swap = _fertile; _fertile = _fertileNext; _fertileNext = swap;
                _empty = false;
                Minimap.Apply(_map, _fertile, Width);
                if (_sidesOn) ForgetSides();
                GameMap.instance.setMapRotation(GameMap.instance.CurrentRotation(), -1, -1, true);
                Culture.ViewRebuilt();
                _earliest = Time.unscaledTime + MinimumGap;
                Plugin.Log.LogInfo($"Ground: view rebuilt ({changed} tiles changed, map {ms:F1} ms).");
            }
            catch (Exception e)
            {
                if (_errors++ < 5) Plugin.Log.LogWarning("Ground: " + e.Message);
            }
        }

        // Number of players with buildings, a keep and a known lord. localMissing: the player on this PC has buildings, but no keep or no
        // lord yet (keep placed by hand).
        private static int Keeps(out bool localMissing)
        {
            var bm = GameBuildingManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            int mask = 0, n = 0, local = players.GetLocalPlayerId();
            localMissing = false;
            foreach (int id in bm.GetAllAliveBuildings())
            {
                int p = bm.GetOwner(id);
                if (p > 0 && p <= 8) mask |= 1 << p;
            }
            for (int p = 1; p <= 8; p++)
            {
                if ((mask & 1 << p) == 0) continue;
                var pos = players.GetPlayerKeepPosition(p);
                if ((pos.X > 0 || pos.Y > 0) && Culture.IsSettled(p)) n++;
                else if (p == local) localMissing = true;
            }
            return n;
        }

        // Checksum over all buildings; 0 = none (menu).
        private static int BuildingState()
        {
            var bm = GameBuildingManagerAPI.Instance;
            int h = 17, n = 0;
            foreach (int id in bm.GetAllAliveBuildings())
            {
                int player = bm.GetOwner(id);
                if (player <= 0) continue;
                var a = bm.GetBeginPosition(id);
                unchecked { h += (player * 31 + a.X) * 7919 + a.Y * 104729; }
                n++;
            }
            return n == 0 ? 0 : h == 0 ? 1 : h;
        }

        // Step per tile from the distance to the nearest building of a European lord, or from the territories (WholeMap).
        private static byte[] Compute()
        {
            var bm = GameBuildingManagerAPI.Instance;
            int n = Width * Width;
            if (_european == null) { _european = new float[n]; _others = new float[n]; _owner = new byte[n]; }
            for (int k = 0; k < n; k++) { _european[k] = _others[k] = float.MaxValue; _owner[k] = 0; }
            for (int p = 0; p < 9; p++) _hasKeep[p] = false;
            foreach (int id in bm.GetAllAliveBuildings())
            {
                int player = bm.GetOwner(id);
                if (player <= 0 || player > 8) continue;
                bool eu = Culture.IsEuropean(player) == true;
                var a = bm.GetBeginPosition(id);
                var b = bm.GetEndPosition(id);
                int x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
                _hasKeep[player] = true; _keepEuropean[player] = eu;
                if (WholeMap || x1 - x0 > 40 || y1 - y0 > 40) continue;   // whole map: only the keeps count
                var target = eu ? _european : _others;
                for (int y = Math.Max(0, y0 - Reach); y <= Math.Min(Width - 1, y1 + Reach); y++)
                {
                    float dy = y < y0 ? y0 - y : y > y1 ? y - y1 : 0;
                    for (int x = Math.Max(0, x0 - Reach); x <= Math.Min(Width - 1, x1 + Reach); x++)
                    {
                        float dx = x < x0 ? x0 - x : x > x1 ? x - x1 : 0;
                        float d = dx * dx + dy * dy;                 // squared, root below
                        int k = y * Width + x;
                        if (d >= target[k] || d > Reach * Reach) continue;
                        target[k] = d;
                        if (eu) _owner[k] = (byte)player;
                    }
                }
            }
            var map = new byte[n];
            if (WholeMap) Territories(map);
            for (int k = 0; k < n; k++)
            {
                int who = _owner[k];
                if (who == 0) continue;
                float d = (float)Math.Sqrt(_european[k]);
                float outside = d + _wave[k] * Math.Min(1f, d / 4f);
                // border to another castle: a transition there too instead of a hard edge
                if (_others[k] != float.MaxValue)
                    outside = Math.Max(outside, FullUpTo + 3f * StepWidth + (d - (float)Math.Sqrt(_others[k])) * .5f * StepWidth / 1.1f);
                int step = (int)Math.Floor(Steps - (outside - FullUpTo) / StepWidth);
                if (step > Steps) step = Steps;
                if (step > map[k] >> 4) map[k] = (byte)(step << 4 | who);
            }
            if (_withFertile) FertileClasses(map);
            return map;
        }

        private static void FertileClasses(byte[] map)
        {
            var tm = GameTileManagerAPI.Instance;
            for (int k = 0; k < map.Length; k++)
            {
                byte f = 0;
                if (map[k] != 0)
                {
                    int id = tm.GetTileId(k % Width, k / Width);
                    if (tm.IsValidTileId(id))
                    {
                        byte type = (byte)tm.GetTileType(id);
                        f = (byte)((type & FertileBits) != 0 ? 2 : (type & 0x01) != 0 ? 1 : 0);
                    }
                }
                _fertileNext[k] = f;
            }
            // neighbours of fertile tiles become edge
            for (int y = 1; y < Width - 1; y++)
                for (int x = 1; x < Width - 1; x++)
                {
                    int k = y * Width + x;
                    if (_fertileNext[k] != 0 || map[k] == 0) continue;
                    for (int dy = -1; dy <= 1 && _fertileNext[k] == 0; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (_fertileNext[k + dy * Width + dx] == 2) { _fertileNext[k] = 1; break; }
                }
        }

        // The whole map split by the nearest keep. Only players with buildings count; without a European keep everything stays
        // desert, without any other keep the whole map turns.
        private static void Territories(byte[] map)
        {
            var players = GamePlayerManagerAPI.Instance;
            int eu = 0, others = 0;
            for (int p = 1; p <= 8; p++)
            {
                if (!_hasKeep[p]) continue;
                var pos = players.GetPlayerKeepPosition(p);
                if (pos.X <= 0 && pos.Y <= 0 || Culture.IsEuropean(p) == null) { _hasKeep[p] = false; continue; }
                _keepX[p] = pos.X; _keepY[p] = pos.Y;
                if (_keepEuropean[p]) eu++; else others++;
            }
            if (eu == 0) return;
            for (int y = 0; y < Width; y++)
                for (int x = 0; x < Width; x++)
                {
                    float dE = float.MaxValue, dA = float.MaxValue;
                    int who = 0;
                    for (int p = 1; p <= 8; p++)
                    {
                        if (!_hasKeep[p]) continue;
                        float dx = x - _keepX[p], dy = y - _keepY[p], d = dx * dx + dy * dy;
                        if (_keepEuropean[p]) { if (d < dE) { dE = d; who = p; } }
                        else if (d < dA) dA = d;
                    }
                    int k = y * Width + x;
                    float inside = others == 0 ? 1000f : ((float)Math.Sqrt(dA) - (float)Math.Sqrt(dE)) * .5f;   // tiles to the border
                    int step = (int)Math.Floor(4f + (inside + _wave[k]) / BorderWidth);
                    if (step > Steps) step = Steps;
                    if (step > 0) map[k] = (byte)(step << 4 | who);
                }
        }

        // Fixed smooth wave of the edge (+-5 tiles) plus scatter per tile (+-1 step), so that no step edges stay visible.
        private static float[] BuildWave()
        {
            var w = new float[Width * Width];
            for (int y = 0; y < Width; y++)
                for (int x = 0; x < Width; x++)
                    w[y * Width + x] = Noise(x, y, 11, 1) * 3.2f + Noise(x, y, 4, 2) * 1.6f + (Random(x, y, 3) - .5f) * 2f * StepWidth;
            return w;
        }

        private static float Noise(int x, int y, int cell, int seed)
        {
            int ix = x / cell, iy = y / cell;
            float fx = x % cell / (float)cell, fy = y % cell / (float)cell;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            float top = Random(ix, iy, seed) * (1 - fx) + Random(ix + 1, iy, seed) * fx;
            float bottom = Random(ix, iy + 1, seed) * (1 - fx) + Random(ix + 1, iy + 1, seed) * fx;
            return (top * (1 - fy) + bottom * fy) * 2 - 1;
        }

        private static float Random(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u;
                h = (h ^ h >> 13) * 1274126177u;
                return ((h ^ h >> 16) & 0xFFFF) / 65535f;
            }
        }

        private static Dictionary<(int, int), Sprite> Load(string folder, Dictionary<string, int> groups)
        {
            var images = new Dictionary<(int, int), Sprite>();
            foreach (var group in groups)
            {
                try
                {
                    foreach (var s in Textures.LoadAtlas(Path.Combine(folder, group.Key), "LordGround_" + group.Key, out _))
                        images[(group.Value, s.Key)] = s.Value;
                }
                catch (Exception e) { Plugin.Log.LogWarning("Ground: " + Path.Combine(folder, group.Key) + ": " + e.Message); }
            }
            return images;
        }
    }
}
