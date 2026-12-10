// Own building art for marked variants (xCara Core 1.0.0): a variant (weaver = marked tanner, sheepfold = marked hunter's hut,
// bazaar = marked inn) draws its own look instead of the template building. Only marked buildings change; unmarked ones (also
// the AI's) stay Vanilla.
//
// The template draws with one GM file from a base image: blocks of size×size images, one block per work/animation state
// (tanner tile_workshops 1729, 18 blocks of 16; hunter tile_buildings2 560, 1 block of 9; inn tile_buildings2 427, 25 per block).
// The atlas holds one block (first … first+blockSize−1); every state block of the template is mapped to it by position in the
// block, so the variant looks the same in every state. One APIShared tile package per variant (LordVariantPackage.CreateForTiles)
// with a predicate on the tile's building (type + published tag + live global id).
//
// Repaint after marking (as the candle maker, H&C 0.6.2): the game repaints a tile only when the native side reports it as
// changed; the mark comes ticks after the building is placed. So each newly published id is repainted once on the Unity thread
// (GUI checks): visible image of the building's tiles replaced, height map like processTestMap, triggerTMTileRefresh.
// Build preview (xCara 08.12.2026, as the candle maker): while the local player places a variant (VariantUi placement mode),
// visible tiles of the template's images WITHOUT a building (= the preview under the cursor) get the variant's image
// (APIShared PaintEvents TileGraphic pass, files of all variants). Real buildings have a building id and stay untouched.
// Display only, not synchronised.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using APIShared;
using APIShared.Presentation;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using UnityEngine;

namespace xCara.Core
{
    public sealed unsafe class VariantArt
    {
        private static readonly List<VariantArt> All = new List<VariantArt>();
        private static bool _pollRegistered;
        private static readonly AccessTools.FieldRef<GameMap, int[,]> PixelHeights = TryField();

        public readonly BuildingVariant V;
        private readonly string _group;
        private readonly int _gm, _first, _blockSize, _blocks, _size;
        private readonly Dictionary<(int file, int image), Sprite> _map = new Dictionary<(int, int), Sprite>();
        private Sprite[] _block;   // own images in tile order of the block
        private int[] _lastIds = new int[0];
        private readonly HashSet<int> _pending = new HashSet<int>();

        /// <summary>Diagnosis: package registered, images mapped, tiles repainted, last state "id:ours/tiles …".</summary>
        public bool Registered { get; private set; }
        public int Frames => _map.Count;
        public long Repainted;
        public volatile string Status = "";
        /// <summary>Diagnosis: marked buildings with foreign tile images at the last check, "id@x,y:name|name …".</summary>
        public volatile string Foreign = "";
        private string _loggedForeign = "";
        private float _nextCheck;

        private VariantArt(BuildingVariant v, string group, int gm, int first, int blockSize, int blocks, int size)
        {
            V = v; _group = group; _gm = gm; _first = first; _blockSize = blockSize; _blocks = Math.Max(1, blocks); _size = Math.Max(1, size);
        }

        public static VariantArt Find(BuildingVariant v) { lock (All) return All.Find(a => ReferenceEquals(a.V, v)); }

        /// <summary>Awake (Unity thread): loads folder\atlas.png/.json (frames "group first" … one block) and registers the
        /// tile package for the marked buildings of <paramref name="v"/>. size = tiles per side of the building.
        /// Returns null (and logs why) when the art is not used; the variant then simply draws as its template.</summary>
        public static VariantArt Register(string ownerGuid, BuildingVariant v, string folder, string group, int gmFile,
                                          int first, int size, int blocks, params int[] descendingAlternates)
        {
            var art = new VariantArt(v, group, gmFile, first, size * size, blocks, size);
            try
            {
                Dictionary<(int file, int image), Sprite> block = AtlasLoader.LoadRange(folder, group, gmFile, first, size * size, "xCara_art_" + v.Name, out string error);
                if (block == null) { CorePlugin.Log.LogWarning($"{v.Name} art: atlas not loaded ({error}) – draws as its template."); return null; }
                for (int b = 0; b < art._blocks; b++)
                    for (int i = 0; i < art._blockSize; i++)
                        art._map[(gmFile, first + b * art._blockSize + i)] = block[(gmFile, first + i)];
                // Second image sets of the template, numbered downwards from the top tile (hunter's hut 3288…3280, run showcase 261208-0855).
                foreach (int top in descendingAlternates ?? new int[0])
                    for (int i = 0; i < art._blockSize; i++)
                        art._map[(gmFile, top - i)] = block[(gmFile, first + i)];
                art._block = new Sprite[art._blockSize];
                for (int i = 0; i < art._blockSize; i++) art._block[i] = block[(gmFile, first + i)];
                LordVariantPackage package = LordVariantPackage.CreateForTiles("xcara-art-" + v.Name.ToLowerInvariant(), art.IsOurs, art._map);
                if (!LordGraphicVariants.TryRegister(ownerGuid, package, out string reason))
                {
                    CorePlugin.Log.LogWarning($"{v.Name} art NOT registered: " + reason);
                    return null;
                }
                art.Registered = true;
                lock (All) All.Add(art);
                CorePlugin.Log.LogInfo($"{v.Name} art: {block.Count} images ({group} {first}…, {art._blocks} state blocks) for marked buildings" +
                                       (reason.Length > 0 ? " (notes: " + reason + ")." : "."));
                return art;
            }
            catch (Exception e)
            {
                CorePlugin.Log.LogError($"{v.Name} art: exception while registering – draws as its template: " + e);
                return null;
            }
        }

        /// <summary>Core (Unity, API ready): repaint of newly marked buildings on the GUI checks, build preview.</summary>
        internal static void RegisterPoll()
        {
            if (_pollRegistered) return;
            _pollRegistered = true;
            if (!PresentationEvents.TryRegister(PresentationOperation.GuiChecks, CorePlugin.Guid, "variant-art", null, _ => PollAll(), out string reason))
                CorePlugin.Log.LogWarning("Variant art: repaint NOT hooked (" + reason + ") – a new variant may show its template until the next repaint.");
            RegisterPreview();
        }

        // ---- Build preview
        public static long PreviewPaints;
        public static volatile bool PreviewRegistered;
        private static bool _previewFailed;

        private static void RegisterPreview()
        {
            try
            {
                // tile_buildings2 (7: sheepfold, bazaar) and tile_workshops (8: weaver) always: a variant may register its art
                // after Core's API-ready step.
                var files = new List<int> { 7, 8 };
                lock (All) foreach (VariantArt a in All) if (!files.Contains(a._gm)) files.Add(a._gm);
                if (!PaintEvents.TryEnableTileGraphicPass(out string reason))
                {
                    CorePlugin.Log.LogWarning("Variant art preview: tile pass unavailable (" + reason + ") – the preview shows the template.");
                    return;
                }
                if (PaintEvents.TryRegisterTileGraphic(CorePlugin.Guid, "variant-preview", OnPreviewTile, out reason, 0, files.ToArray()))
                {
                    PreviewRegistered = true;
                    CorePlugin.Log.LogInfo("Variant art preview registered (files " + string.Join(",", files) + ", only while placing a variant, tiles without a building).");
                }
                else CorePlugin.Log.LogWarning("Variant art preview NOT registered: " + reason);
            }
            catch (Exception e) { CorePlugin.Log.LogError("Variant art preview: exception: " + e); }
        }

        private static void OnPreviewTile(ref TileGraphicPaint paint)
        {
            if (_previewFailed || paint.Pass != TileGraphicPass.VisibleTile || paint.IsClaimed) return;
            try
            {
                VariantArt art = null;
                lock (All)
                    foreach (VariantArt a in All)
                        if (a._gm == paint.File && a.V.PlacementMode()) { art = a; break; }
                if (art == null || !art._map.TryGetValue((paint.File, paint.Image), out Sprite sprite)) return;
                GameMapTile tile = paint.Tile;
                if (ReferenceEquals(tile, null)) return;
                GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
                if (!tiles.IsTileInsideMapBounds(tile.gameMapX, tile.gameMapY)) return;
                int id = tiles.GetTileId(tile.gameMapX, tile.gameMapY);
                if (!tiles.IsValidTileId(id) || tiles.GetTileBuildingId(id) != 0) return;   // real buildings: never
                if (!paint.TryClaim()) return;
                tile.tileImage = sprite;
                Interlocked.Increment(ref PreviewPaints);
            }
            catch (Exception e)
            {
                _previewFailed = true;
                CorePlugin.Log.LogError("Variant art preview switched off (exception in paint): " + e);
            }
        }

        private static void PollAll()
        {
            VariantArt[] arts;
            lock (All) arts = All.ToArray();
            foreach (VariantArt a in arts) a.Poll();
        }

        // Paint (Unity thread): value comparisons + one read of the published table and the live building.
        private bool IsOurs(WorldTileInfo tile) => tile.BuildingType == V.BaseType && TaggedLive(tile.BuildingId);

        private bool TaggedLive(int id)
        {
            if (id <= 0) return false;
            GameBuilding* b = BuildingVariant.Ptr(id, 0);
            return b != null && V.IsTagged(id, b->r_GlobalId);
        }

        private void Poll()
        {
            if (!Registered) return;
            Polls++;
            try
            {
                int[] ids = V.PublishedIds();
                if (!Same(ids, _lastIds))
                {
                    foreach (int id in ids) if (Array.IndexOf(_lastIds, id) < 0) _pending.Add(id);
                    _pending.RemoveWhere(p => Array.IndexOf(ids, p) < 0);
                    _lastIds = ids;
                }
                if (_pending.Count > 0 && GameMap.instance != null && TilemapManager.instance != null)
                {
                    var done = new List<int>();
                    foreach (int id in _pending) if (Visit(id, true, out _, out _)) done.Add(id);
                    foreach (int id in done) _pending.Remove(id);
                }
                if (Time.realtimeSinceStartup >= _nextCheck)
                {
                    _nextCheck = Time.realtimeSinceStartup + 1f;
                    var sb = new System.Text.StringBuilder();
                    var fb = new System.Text.StringBuilder();
                    foreach (int id in ids)
                    {
                        if (!Visit(id, false, out int tiles, out int ours)) { sb.Append(id).Append(":-").Append(_lastMiss).Append(' '); continue; }
                        sb.Append(id).Append(':').Append(ours).Append('/').Append(tiles).Append(' ');
                        if (ours < tiles)
                        {
                            _pending.Add(id);   // repaint again
                            fb.Append(id).Append('@').Append(_lastForeign).Append(' ');
                        }
                    }
                    Status = sb.ToString().Trim();
                    Foreign = fb.ToString().Trim();
                    if (Foreign.Length > 0 && Foreign != _loggedForeign) CorePlugin.Log.LogInfo($"{V.Name} art: foreign tiles on marked buildings: {Foreign}");
                    _loggedForeign = Foreign;
                }
            }
            catch (Exception e)
            {
                Registered = false;   // repaint off, the package stays
                CorePlugin.Log.LogError($"{V.Name} art: repaint switched off (exception): " + e);
            }
        }

        private static bool Same(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // All tiles of the building (window around its top-left tile, the tile's building id must match).
        private bool Visit(int id, bool repaint, out int tiles, out int ours)
        {
            tiles = ours = 0;
            GameMap map = GameMap.instance;
            _lastMiss = "";
            if (map == null) { _lastMiss = "map"; return false; }
            if (!TaggedLive(id)) { _lastMiss = "untagged"; return false; }
            GameBuilding* b = BuildingVariant.Ptr(id, 0);
            if (b == null) { _lastMiss = "gone"; return false; }
            int ox = b->r_TilePositionXBegin, oy = b->r_TilePositionYBegin;
            var foreign = new List<string>();
            int seen = 0; string firstName = ""; var names = new List<string>();
            GameTileManagerAPI t = GameTileManagerAPI.Instance;
            int[,] heights = repaint && PixelHeights != null ? PixelHeights(map) : null;
            for (int y = oy - 2; y <= oy + _size + 1; y++)
                for (int x = ox - 2; x <= ox + _size + 1; x++)
                {
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    int tid = t.GetTileId(x, y);
                    if (!t.IsValidTileId(tid) || t.GetTileBuildingId(tid) != id) continue;
                    map.mapGameTileToTilemapCoord(x, y, out int mx, out int my);
                    GameMapTile tile = map.getMapTile(mx, my);
                    if (tile == null || tile.tileImage == null) continue;
                    string name = tile.tileImage.name ?? "";
                    seen++; if (firstName.Length == 0) firstName = name;
                    if (!name.StartsWith("tile_land", StringComparison.Ordinal) && names.Count < 9) names.Add(x + "," + y + "=" + name);
                    if (name.StartsWith(AtlasLoader.SpritePrefix, StringComparison.Ordinal)) { tiles++; ours++; continue; }
                    // Only tiles with an image of the template count (a 5×5 inn also has plain ground tiles, run basar 261208-0808).
                    if (!TryImage(name, out int image)) continue;
                    tiles++;
                    if (foreign.Count < 4) foreign.Add(name);
                    if (!repaint) continue;
                    // Known number → its image; an unknown image set of the group → our image by the tile's place in the block.
                    if (!_map.TryGetValue((_gm, image), out Sprite sprite))
                    {
                        int k = TileIndex(x - ox, y - oy, _size);
                        if (k < 0 || _block == null || k >= _block.Length) continue;
                        sprite = _block[k];
                    }
                    tile.tileImage = sprite;
                    if (heights != null && tile.row >= 0 && tile.row < heights.GetLength(0) && tile.column >= 0 && tile.column < heights.GetLength(1))
                        heights[tile.row, tile.column] = (int)(tile.height * 32f + (sprite.rect.height - 32f) / 2f);
                    TilemapManager.instance.triggerTMTileRefresh(new Vector2Int(mx, my), tile.row, tile.column, false);
                    ours++;
                    Interlocked.Increment(ref Repainted);
                }
            _lastForeign = ox + "," + oy + ":" + string.Join("|", foreign);
            if (tiles == 0) _lastMiss = "noTiles(" + seen + " seen, origin " + ox + "," + oy + ", other images: " + string.Join("|", names) + ")";
            return tiles > 0;
        }
        private string _lastForeign = "", _lastMiss = "";
        /// <summary>Diagnosis: GUI-check polls.</summary>
        public long Polls;

        // Vanilla sprite name "tile_workshops 1735" → 1735 (only the template's range).
        private bool TryImage(string name, out int image)
        {
            image = 0;
            if (!name.StartsWith(_group + " ", StringComparison.Ordinal)) return false;
            string rest = name.Substring(_group.Length + 1).Trim().TrimEnd('x');
            return int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out image) && image > 0;
        }

        /// <summary>Index of the tile (dx, dy) in a size×size block: rows of the diamond from the back corner (dx+dy ascending),
        /// within a row dx descending (hunter 3×3: 0,0 | 1,0 0,1 | 2,0 1,1 0,2 | 2,1 1,2 | 2,2). −1 outside.</summary>
        public static int TileIndex(int dx, int dy, int size)
        {
            if (dx < 0 || dy < 0 || dx >= size || dy >= size) return -1;
            int index = 0;
            for (int s = 0; s < dx + dy; s++)
                index += Math.Min(s, size - 1) - Math.Max(0, s - size + 1) + 1;
            return index + (Math.Min(dx + dy, size - 1) - dx);
        }

        private static AccessTools.FieldRef<GameMap, int[,]> TryField()
        {
            try { return AccessTools.FieldRefAccess<GameMap, int[,]>("pixelHeightMap"); } catch { return null; }
        }
    }
}
