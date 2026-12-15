// Wooden palisade on the low walls of European lords. APIShared can only replace one image by one image per package;
// here the choice also depends on the tile (low wall, crenel next to it). The rule therefore runs as its own paint
// registration before the lord packages (Order 90 < LordGraphicVariants.PaintOrder 100) and claims the image.
// Atlas numbers (built by the converter): tile_walls 1064-1104, anim_castle 2000+n / 3000+n (corner pieces), and the
// Stronghold corner caps anim_castle 44-83 for the fallback in OnCorner.
// Lords with their own wall package (see ReadOwnWalls) keep their walls: no palisade, no corner caps, no raised keep units.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using APIShared.Presentation;
using SHCDESE.API;
using UnityEngine;

namespace xCara.LordGraphicsDE
{
    internal static class Palisade
    {
        private const int Order = 90, CornerOrder = 110, Walls = 10, Land = 12, FillPieces = 54;
        private static readonly Dictionary<long, Sprite> Images = new Dictionary<long, Sprite>();
        private static readonly Dictionary<int, bool> AllowedPerPlayer = new Dictionary<int, bool>();
        private static readonly Dictionary<long, int> WallOwners = new Dictionary<long, int>();
        private static float _nextForget;
        private static int _errors, _corners;

        internal static void Register(string package)
        {
            try
            {
                Load(Path.Combine(package, "tile_walls"), Walls, 1000);
                Load(Path.Combine(package, "anim_castle"), FillPieces, 2000);
                Load(Path.Combine(package, "anim_castle"), FillPieces, 44, 83);   // Stronghold corner caps (fallback, see OnCorner)
            }
            catch (Exception e) { Plugin.Log.LogWarning("Palisade off: " + e.Message); return; }
            if (Images.Count == 0) { Plugin.Log.LogWarning("Palisade off: no images under " + package); return; }
            string reason;
            if (!PaintEvents.TryEnableTileGraphicPass(out reason) ||
                !PaintEvents.TryRegisterTileGraphic(Plugin.Guid, "palisade", OnTile, out reason, Order, new[] { Land }) ||
                !PaintEvents.TryRegisterChevron(Plugin.Guid, "palisade", OnSide, out reason, Order, new[] { Walls }) ||
                !PaintEvents.TryRegisterLayer(PaintLayer.WallFillin, Plugin.Guid, "palisade", OnFillPiece, out reason, Order) ||
                !PaintEvents.TryRegisterLayer(PaintLayer.WallFillin, Plugin.Guid, "corner", OnCorner, out reason, CornerOrder))
                Plugin.Log.LogWarning("Palisade not (fully) available: " + reason);
            else
                Plugin.Log.LogInfo($"Palisade registered, {Images.Count} images.");
        }

        private static void Load(string folder, int file, int from, int to = int.MaxValue)
        {
            string png = Path.Combine(folder, "atlas.png"), json = Path.Combine(folder, "atlas.json");
            if (!File.Exists(png) || !File.Exists(json)) return;
            string text = File.ReadAllText(json);
            Texture2D texture = null;
            float ppu = Number(text, "pixelsPerUnit", 64);
            foreach (Match m in Regex.Matches(text, "\"name\"\\s*:\\s*\"(?<n>[^\"]+)\"\\s*,\\s*\"rect\"\\s*:\\s*\\{(?<r>[^}]*)\\}(\\s*,\\s*\"pivot\"\\s*:\\s*\\{(?<p>[^}]*)\\})?"))
            {
                string name = m.Groups["n"].Value;
                int i = name.LastIndexOfAny(new[] { ' ', '-' });
                if (i < 0 || !int.TryParse(name.Substring(i + 1).TrimEnd('x'), out int nr) || nr < from || nr > to) continue;
                if (texture == null)
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "palisade_" + file, wrapMode = TextureWrapMode.Clamp };
                    if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(png), true)) throw new InvalidDataException(png + " not readable");
                    UnityEngine.Object.DontDestroyOnLoad(texture);
                }
                string r = m.Groups["r"].Value, p = m.Groups["p"].Success ? m.Groups["p"].Value : "";
                var sprite = Sprite.Create(texture, new Rect(Number(r, "x", 0), Number(r, "y", 0), Number(r, "w", 0), Number(r, "h", 0)),
                    new Vector2(Number(p, "x", 0.5f), Number(p, "y", 0.5f)), ppu, 0, SpriteMeshType.FullRect);
                sprite.name = name;
                UnityEngine.Object.DontDestroyOnLoad(sprite);
                Images[Key(file, nr)] = sprite;
            }
        }

        private static float Number(string block, string field, float fallback)
        {
            var m = Regex.Match(block, "\"" + field + "\"\\s*:\\s*(-?[0-9.eE+-]+)");
            return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : fallback;
        }

        private static long Key(int file, int nr) => ((long)file << 32) | (uint)nr;
        private static bool Image(int file, int nr, out Sprite sprite) => Images.TryGetValue(Key(file, nr), out sprite);

        private static void OnTile(ref TileGraphicPaint paint)
        {
            if (paint.Pass != TileGraphicPass.VisibleTile || paint.IsClaimed || paint.Tile == null) return;
            try
            {
                int x = paint.Tile.gameMapX, y = paint.Tile.gameMapY;
                if (!WallKind(x, y, out bool crenel)) return;
                int img = paint.Image, target = 0;
                if (paint.File != Land) return;
                if (!crenel)
                {
                    if (img == 172) target = 1073;
                    else if (img >= 97 && img <= 112) target = 1073 + (img - 97) % 8;
                }
                else
                {
                    // crenel, gap and floor become stakes; variant by tile position, so double drawn ones match
                    if ((img >= 304 && img <= 315) || (img >= 113 && img <= 133) || (img >= 97 && img <= 112)) target = 1089 + ((x * 3 + y * 5) & 7);
                    else if (img == 172) target = 1073;
                }
                if (target == 0 || !Image(Walls, target, out Sprite sprite) || !Allowed(x, y) || !paint.TryClaim()) return;
                paint.Tile.tileImage = sprite;
            }
            catch (Exception e) { Error(e); }
        }

        private static void OnSide(ref ChevronPaint paint)
        {
            if (paint.IsClaimed || paint.Tile == null || paint.Image < 0 || paint.Image >= 64) return;
            try
            {
                int x = paint.Tile.gameMapX, y = paint.Tile.gameMapY;
                if (!WallKind(x, y, out bool crenel)) return;
                int target = (crenel ? 1097 : 1064) + paint.Image % 8;
                if (Image(Walls, target, out Sprite sprite) && Allowed(x, y)) paint.TryReplace(sprite);
            }
            catch (Exception e) { Error(e); }
        }

        private static void OnFillPiece(ref LayerPaint paint)
        {
            if (paint.IsClaimed || paint.Renderer == null || GameMap.instance == null) return;
            try
            {
                if (!GameTile(paint.X, paint.Y, out int x, out int y)) return;
                var tm = GameTileManagerAPI.Instance;
                if (!OnLowWall(tm, x, y) || !Allowed(x, y)) return;
                if (!((NextToCrenel(tm, x, y) && Image(FillPieces, 3000 + paint.Image, out Sprite sprite)) ||
                      Image(FillPieces, 2000 + paint.Image, out sprite)) || !paint.TryClaim()) return;
                paint.Renderer.sprite = sprite;
            }
            catch (Exception e) { Error(e); }
        }

        // Diagonal walls get a corner cap from the game (anim_castle 44-83, WallFillin). APIShared replaces only some of them;
        // the high variants (for example 63/64 on high walls) stayed yellow Crusader sandstone. This runs after APIShared
        // (order 110 > LordGraphicVariants.PaintOrder 100): what is still unclaimed gets the Stronghold image.
        private static void OnCorner(ref LayerPaint paint)
        {
            if (paint.IsClaimed || paint.Renderer == null || paint.Image < 44 || paint.Image > 83 || GameMap.instance == null) return;
            try
            {
                if (!GameTile(paint.X, paint.Y, out int x, out int y) || !Allowed(x, y)) return;
                if (!Image(FillPieces, paint.Image, out Sprite sprite) || !paint.TryClaim()) return;
                paint.Renderer.sprite = sprite;
                if (_corners++ < 8) Plugin.Log.LogInfo($"Corner cap {paint.Image} at {x},{y} replaced (APIShared had not claimed it).");
            }
            catch (Exception e) { Error(e); }
        }

        // Fill pieces often lie on the tile next to the low wall. Wood only if the own tile is a low wall, or - without an
        // own wall - the neighbours are mostly low walls. A high wall on the own tile never gets wood.
        private static bool OnLowWall(GameTileManagerAPI tm, int x, int y)
        {
            int tid = tm.GetTileId(x, y);
            if (tm.IsValidTileId(tid))
            {
                if (((uint)tm.GetTilePropertyFlag(tid) & 0x10000u) != 0)
                    return true;
                if (tm.GetTilePlayerOwnerId(tid) > 0)
                    return false;                        // own tile is a high wall
            }
            int low = 0, high = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    int t = tm.GetTileId(x + dx, y + dy);
                    if (!tm.IsValidTileId(t) || tm.GetTilePlayerOwnerId(t) <= 0)
                        continue;
                    uint f = (uint)tm.GetTilePropertyFlag(t);
                    // low crenels (CrenelatedLow 0x200 without IsLowWall) next to a low wall count as low wall
                    if ((f & 0x10000u) != 0 || ((f & 0x200u) != 0 && NextToLow(tm, x + dx, y + dy))) low++; else high++;
                }
            return low > 0 && low >= high;
        }

        // a neighbouring tile is a low crenel (CrenelatedLow without IsLowWall, itself next to a low wall)
        private static bool NextToCrenel(GameTileManagerAPI tm, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int t = tm.GetTileId(x + dx, y + dy);
                    if (!tm.IsValidTileId(t)) continue;
                    uint f = (uint)tm.GetTilePropertyFlag(t);
                    if ((f & 0x200u) != 0 && (f & 0x10000u) == 0 && NextToLow(tm, x + dx, y + dy))
                        return true;
                }
            return false;
        }

        private static bool NextToLow(GameTileManagerAPI tm, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int t = tm.GetTileId(x + dx, y + dy);
                    if ((dx != 0 || dy != 0) && tm.IsValidTileId(t) && ((uint)tm.GetTilePropertyFlag(t) & 0x10000u) != 0)
                        return true;
                }
            return false;
        }

        // owner with neighbour search (wall sides and fill pieces partly lie on tiles without an own owner)
        private static int OwnerAround(GameTileManagerAPI tm, int x, int y)
        {
            int s = Owner(tm, x, y);
            if (s > 0)
                return s;
            for (int r = 1; r <= 2; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r)
                            continue;
                        int id = tm.GetTileId(x + dx, y + dy);
                        if (tm.IsValidTileId(id) && tm.GetTilePlayerOwnerId(id) > 0)
                            return WallOwner(tm, x + dx, y + dy);
                    }
            return -1;
        }

        private static int Owner(GameTileManagerAPI tm, int x, int y)
        {
            int id = tm.GetTileId(x, y);
            if (!tm.IsValidTileId(id))
                return -1;
            ushort g = tm.GetTileBuildingId(id);
            if (g != 0)
                return GameBuildingManagerAPI.Instance.GetOwner(g);
            // Walls have no building; the wall tile carries its owner itself (see WallOwner).
            if (tm.GetTilePlayerOwnerId(id) <= 0)
                return -1;
            return WallOwner(tm, x, y);
        }

        // Player with the nearest keep (at most 80 tiles away), 0 = none. With clear: only if it is closer than 0.7 times the
        // second nearest keep. For wall pieces far from any building, e.g. a wall closing a gap between rocks.
        private static readonly int[] KeepX = new int[9], KeepY = new int[9];
        private static float _keepsUntil;
        private static int NearestKeep(int x, int y, bool clear = false)
        {
            if (Time.unscaledTime >= _keepsUntil)
            {
                _keepsUntil = Time.unscaledTime + 20f;
                var players = GamePlayerManagerAPI.Instance;
                for (int p = 1; p <= 8; p++)
                {
                    KeepX[p] = KeepY[p] = 0;
                    try { var pos = players.GetPlayerKeepPosition(p); KeepX[p] = pos.X; KeepY[p] = pos.Y; } catch { }
                }
            }
            int who = 0; long best = 80 * 80, second = long.MaxValue;
            for (int p = 1; p <= 8; p++)
            {
                if (KeepX[p] <= 0 && KeepY[p] <= 0) continue;
                long dx = x - KeepX[p], dy = y - KeepY[p], d = dx * dx + dy * dy;
                if (d < best) { second = best == 80 * 80 ? second : best; best = d; who = p; }
                else if (d < second) second = d;
            }
            if (clear && who > 0 && second != long.MaxValue && best * 2 > second) return 0;
            return who;
        }

        private static int WallOwner(GameTileManagerAPI tm, int x, int y)
        {
            long key = ((long)x << 16) | (ushort)y;
            if (WallOwners.TryGetValue(key, out int cached))
                return cached;
            if (WallOwners.Count > 200000)
                WallOwners.Clear();
            // The tile owner number is the player number minus 1 (measured: 1/2, 2/3, 3/4 without exception). This owner
            // is final. Number 0 is ambiguous (player 1 or nobody): only then the keep territory decides, then the nearest
            // owned building, then the nearest keep.
            int tid = tm.GetTileId(x, y);
            int k = tm.IsValidTileId(tid) ? tm.GetTilePlayerOwnerId(tid) : 0;
            if (k > 0 && k < 8)
                return WallOwners[key] = k + 1;
            int g = NearestKeep(x, y, true);
            if (g <= 0) g = BuildingOwnerAround(tm, x, y, 10);
            if (g > 0)
                WallOwners[key] = g;   // without a building nearby do not remember it (a tower may be built later)
            return g > 0 ? g : -1;
        }

        private static int BuildingOwnerAround(GameTileManagerAPI tm, int x, int y, int r)
        {
            for (int d = 1; d <= r; d++)
                for (int dy = -d; dy <= d; dy++)
                    for (int dx = -d; dx <= d; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != d)
                            continue;
                        int id = tm.GetTileId(x + dx, y + dy);
                        if (!tm.IsValidTileId(id))
                            continue;
                        ushort g = tm.GetTileBuildingId(id);
                        if (g == 0)
                            continue;
                        int o = GameBuildingManagerAPI.Instance.GetOwner(g);
                        if (o > 0)
                            return o;
                    }
            return -1;
        }

        // low wall (tile flag IsLowWall 0x10000) or a row of crenels next to it (CrenelatedLow 0x200 without IsLowWall)
        private static bool WallKind(int x, int y, out bool crenel)
        {
            crenel = false;
            var tm = GameTileManagerAPI.Instance;
            int t = tm.GetTileId(x, y);
            if (!tm.IsValidTileId(t)) return false;
            uint flags = (uint)tm.GetTilePropertyFlag(t);
            if ((flags & 0x10000u) != 0) return true;
            crenel = (flags & 0x200u) != 0 && NextToLow(tm, x, y);
            return crenel;
        }

        // European lords only, AI and human players (Culture.cs)
        private static bool Allowed(int x, int y)
        {
            var tm = GameTileManagerAPI.Instance;
            int player = OwnerAround(tm, x, y);
            if (player <= 0) player = BuildingOwnerAround(tm, x, y, 10);
            if (player <= 0) player = NearestKeep(x, y);
            if (player <= 0) return false;
            if (Time.unscaledTime >= _nextForget)
            {
                AllowedPerPlayer.Clear();
                WallOwners.Clear();
                _nextForget = Time.unscaledTime + 20f;
            }
            if (AllowedPerPlayer.TryGetValue(player, out bool yes)) return yes;
            if (IsAi(player))
            {
                var lord = GamePlayerManagerAPI.Instance.GetAILord(player);
                string custom = (GameAIManagerAPI.Instance.GetCustomAILordNameByPlayerId(player) ?? "").Trim();
                bool own = custom.Length > 0 ? OwnWallLords.Contains(custom) : OwnWallAll || OwnWallAiLords.Contains(lord.ToString());
                yes = Culture.IsEuropean(player) == true && !own;
            }
            else
            {
                bool? european = Culture.IsEuropean(player);
                if (european == null) return false;             // lord not there yet: ask again later
                yes = european.Value;
            }
            return AllowedPerPlayer[player] = yes;
        }

        /// <summary>True when the tile's wall owner is a European lord without its own wall package.</summary>
        internal static bool AllowedFor(int x, int y) => Allowed(x, y);

        // Lords with their own wall package keep their walls. A package in LordVariantPackages that has a folder tile_walls or
        // tile_castle exempts the lords it selects by name: every name in "customLords" (custom lords, compared like APIShared:
        // ordinal) and every vanilla lord in "aiLords" (players without a custom lord name; "*" = all AI). Example: a package
        // { "aiLords": ["SK_ABBOT"], "customLords": ["Bishop"] } with Reconquista walls gives those two its own castle look, and
        // they get no palisade. APIShared draws such a package before the lordGraphicsTypes packages (selection stages
        // customLords, aiLords, lordGraphicsTypes). Names from the setting [Castle] OwnWallLords are added to the custom lords.
        private static readonly HashSet<string> OwnWallLords = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> OwnWallAiLords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool OwnWallAll;
        private static readonly string[] WallFolders = { "tile_walls", "tile_castle" };

        // Once at start, before the first paint registration. packages = LordVariantPackages, extra = names separated by commas.
        internal static void ReadOwnWalls(string packages, string extra)
        {
            foreach (string name in (extra ?? "").Split(','))
                if (name.Trim().Length > 0) OwnWallLords.Add(name.Trim());
            try
            {
                if (Directory.Exists(packages))
                    foreach (string package in Directory.GetDirectories(packages))
                    {
                        string json = Path.Combine(package, "package.json");
                        if (!File.Exists(json) || !Array.Exists(WallFolders, f => Directory.Exists(Path.Combine(package, f)))) continue;
                        try
                        {
                            string text = File.ReadAllText(json);
                            foreach (string name in Names(text, "customLords")) OwnWallLords.Add(name);
                            foreach (string name in Names(text, "aiLords"))
                                if (name == "*") OwnWallAll = true; else OwnWallAiLords.Add(name);
                        }
                        catch (Exception e) { Plugin.Log.LogWarning("Own walls: " + Path.GetFileName(package) + " not readable: " + e.Message); }
                    }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Own walls: packages not readable: " + e.Message); }
            var all = new List<string>(OwnWallLords);
            foreach (string lord in OwnWallAiLords) all.Add(lord);
            if (OwnWallAll) all.Add("all AI lords without a custom name");
            all.Sort(StringComparer.OrdinalIgnoreCase);
            if (all.Count > 0) Plugin.Log.LogInfo("Lords with their own walls (no palisade): " + string.Join(", ", all.ToArray()));
        }

        // Names from a field "field": "a" or "field": ["a", "b"] of a package.json (no JSON parser referenced, hence patterns).
        internal static List<string> Names(string json, string field)
        {
            var names = new List<string>();
            Match m = Regex.Match(json ?? "", "\"" + field + "\"\\s*:\\s*(?:\\[(?<a>(?:\\s*\"(?:[^\"\\\\]|\\\\.)*\"\\s*,?)*)\\s*\\]|(?<a>\"(?:[^\"\\\\]|\\\\.)*\"))");
            if (!m.Success) return names;
            foreach (Match n in Regex.Matches(m.Groups["a"].Value, "\"(?<n>(?:[^\"\\\\]|\\\\.)*)\""))
            {
                string name = n.Groups["n"].Value;
                if (name.IndexOf('\\') >= 0)
                    try { name = Regex.Unescape(name); } catch (ArgumentException) { }
                name = name.Trim();
                if (name.Length > 0) names.Add(name);
            }
            return names;
        }

        private static bool IsAi(int player)
        {
            try { return GamePlayerManagerAPI.Instance.IsAIPlayer(player); } catch { return false; }
        }

        // Inverse of GameMap.mapGameTileToTilemapCoord (as in APIShared LordTilemapCoordinates.ToGameTile, MIT).
        internal static bool GameTile(int tileMapX, int tileMapY, out int gameX, out int gameY)
        {
            gameX = gameY = 0;
            int size = GameMap.tilemapSize, turn;
            switch (GameMap.instance.CurrentRotation())
            {
                case Enums.Dircs.North: turn = 0; break;
                case Enums.Dircs.East: turn = 1; break;
                case Enums.Dircs.South: turn = 2; break;
                case Enums.Dircs.West: turn = 3; break;
                default: return false;
            }
            if (size <= 0) return false;
            int half = size / 2, offset = (800 - size) / 2;
            int t = tileMapX + 1 + tileMapY + 1 - half, s = size - t;
            int x = tileMapX + 1 - t / 2 + s / 2, y = s + half - x, a, b;
            switch (turn)
            {
                case 1: b = x + 1; a = size - y; break;
                case 2: a = size - 1 - x; b = size - 1 - y; break;
                case 3: b = size - x; a = y + 1; break;
                default: a = x; b = y; break;
            }
            gameX = a + offset;
            gameY = b + offset;
            return true;
        }

        private static void Error(Exception e)
        {
            if (_errors++ < 5) Plugin.Log.LogWarning("Palisade: " + e);
        }
    }
}
