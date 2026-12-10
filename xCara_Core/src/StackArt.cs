// Own stack art on stockpile sectors (xCara Core).
//
// Native image: APIShared writes the fill-level placeholder of the good's look (VanillaFill) into a claimed sector – e.g. wax as
// stone stack (tile_goods 265–456), candles as flour (905–1032), woollen goods as iron (713–904); visible without the mod.
// With the mod one APIShared tile package per good (LordVariantPackage.CreateForTiles) replaces exactly these images, but only on
// sectors that carry the good according to CoreSim's table (CoreSim.SectorClaim, published every refresh). Real stone/flour/iron
// stays Vanilla. The stacks have no ground (no game pixels in the repository): once the game graphics are loaded, InsertGround
// puts the Vanilla stockpile ground (tile_goods 5–8, from the user's game) under every own tile image.
//
// Repaint: the game paints a tile only when the native side reports it changed. Claim and table come in different ticks; so Poll
// checks the tiles of claimed sectors every second and replaces placeholder images that are still visible. Presentation only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using APIShared;
using APIShared.Presentation;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using UnityEngine;

namespace xCara.Core
{
    public static class StackArt
    {
        public const string Group = "tile_goods";
        public const int GmFile = 15;
        /// <summary>Supported placeholder looks: Vanilla good → first tile image and count (stack levels × 4 tiles).</summary>
        private static readonly Dictionary<int, (int First, int Count)> Looks = new Dictionary<int, (int, int)>
        {
            { 4, (265, 192) },   // stone, 48 levels
            { 16, (905, 128) },  // flour, 32 levels
            { 6, (713, 192) },   // iron, 48 levels
        };
        private sealed class Art
        {
            public CoreGood Good;
            public int First, Count;
            public Dictionary<(int file, int image), Sprite> Sprites;
        }
        private static readonly List<Art> Arts = new List<Art>();

        // ---- Diagnosis
        public static volatile bool Registered;
        public static volatile int Frames;
        public static long Repainted;
        private static volatile string _status = "";
        public static string Status => _status;

        /// <summary>Core Start (Unity, after every chain declared its goods): load atlases, register tile packages.</summary>
        internal static void Register()
        {
            foreach (CoreGood g in CoreGoods.All)
            {
                if (g.StackArtFolder == null) continue;
                if (!Looks.TryGetValue(g.LookGood, out var range))
                { CorePlugin.Log.LogInfo($"Stack art {g.Id}: placeholder look {g.LookGood} has no own stack art (supported: 4, 6, 16) – sectors show the Vanilla placeholder."); continue; }
                var a = new Art { Good = g, First = range.First, Count = range.Count };
                try
                {
                    a.Sprites = AtlasLoader.LoadRange(g.StackArtFolder, Group, GmFile, a.First, a.Count, "xCara_stack_" + g.Id, out string error);
                    if (a.Sprites == null) { CorePlugin.Log.LogWarning($"Stack art {g.Id}: atlas not loaded ({error})."); continue; }
                    int index = g.Index;
                    LordVariantPackage package = LordVariantPackage.CreateForTiles("stack-" + g.Id, t => Fits(t, index), a.Sprites);
                    if (LordGraphicVariants.TryRegister(CorePlugin.Guid, package, out string reason))
                    {
                        Registered = true;
                        Frames += a.Sprites.Count;
                        lock (Arts) Arts.Add(a);
                        CorePlugin.Log.LogInfo($"Stack art {g.Id}: {a.Sprites.Count} tile images (tile_goods {a.First}–{a.First + a.Count - 1}) " +
                                               "registered for sectors with this good only" + (reason.Length > 0 ? " (notes: " + reason + ")." : "."));
                    }
                    else CorePlugin.Log.LogWarning($"Stack art {g.Id} NOT registered: " + reason);
                }
                catch (Exception e) { CorePlugin.Log.LogError($"Stack art {g.Id}: exception while registering: " + e); }
            }
        }

        // Paint (Unity thread): value comparisons and one read of the published table only.
        private static bool Fits(WorldTileInfo tile, int index) =>
            tile.BuildingType == eStructs.STRUCT_GOODS_YARD && CoreSim.SectorClaim(tile.BuildingId) == index;

        private static Art ArtOf(int index)
        {
            lock (Arts) foreach (Art a in Arts) if (a.Good.Index == index) return a;
            return null;
        }

        // ================================================================ Repaint (every second)

        private static float _next;
        private static readonly AccessTools.FieldRef<GameMap, int[,]> PixelHeights = TryField();
        private static AccessTools.FieldRef<GameMap, int[,]> TryField()
        {
            try { return AccessTools.FieldRefAccess<GameMap, int[,]>("pixelHeightMap"); } catch { return null; }
        }

        /// <summary>After APIShared is ready (Unity): hook the repaint to the GUI checks (Plugin.Update is not called in game).</summary>
        internal static void RegisterPoll()
        {
            if (!Registered) return;
            if (PresentationEvents.TryRegister(PresentationOperation.GuiChecks, CorePlugin.Guid, "stockpile-stack-art", null, _ => Poll(), out string reason))
                CorePlugin.Log.LogInfo("Stack art: repaint hooked to the GUI checks.");
            else CorePlugin.Log.LogWarning("Stack art: repaint NOT hooked (" + reason + ") – newly claimed sectors show the placeholder until the next repaint.");
        }

        public static long Polls, PollRuns;
        public static volatile string PollNote = "";

        internal static void Poll()
        {
            Interlocked.Increment(ref Polls);
            if (!Registered || Time.realtimeSinceStartup < _next) return;
            if (!_ground) InsertGround();
            _next = Time.realtimeSinceStartup + 1f;
            try
            {
                GameMap map = GameMap.instance;
                if (map == null || TilemapManager.instance == null) { PollNote = "map=" + (map != null) + " tilemap=" + (TilemapManager.instance != null); return; }
                Interlocked.Increment(ref PollRuns);
                var sb = new System.Text.StringBuilder();
                int[] claimed = CoreSim.ClaimedSectors();
                PollNote = "claimed=" + claimed.Length;
                foreach (int id in claimed)
                {
                    Art art = ArtOf(CoreSim.SectorClaim(id));
                    if (art?.Sprites == null || !CoreSim.TrySectorOrigin(id, out int ox, out int oy)) { sb.Append(id).Append("?o "); continue; }
                    Visit(map, id, ox, oy, art, out int tiles, out int ours);
                    sb.Append(id).Append(art.Good.Id[0]).Append(':').Append(ours).Append('/').Append(tiles).Append(' ');
                }
                _status = sb.ToString().Trim();
            }
            catch (Exception e)
            {
                Registered = false;   // stop repainting, the tile packages stay
                PollNote = "exception " + e.GetType().Name;
                CorePlugin.Log.LogError("Stack art: repaint switched off (exception): " + e);
            }
        }

        private static void Visit(GameMap map, int id, int ox, int oy, Art art, out int tiles, out int ours)
        {
            tiles = ours = 0;
            GameTileManagerAPI t = GameTileManagerAPI.Instance;
            int[,] heights = PixelHeights != null ? PixelHeights(map) : null;
            for (int y = oy - 1; y <= oy + 2; y++)
                for (int x = ox - 1; x <= ox + 2; x++)
                {
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    int tid = t.GetTileId(x, y);
                    if (!t.IsValidTileId(tid) || t.GetTileBuildingId(tid) != id) continue;
                    map.mapGameTileToTilemapCoord(x, y, out int mx, out int my);
                    GameMapTile tile = map.getMapTile(mx, my);
                    if (tile == null || tile.tileImage == null) continue;
                    tiles++;
                    string name = tile.tileImage.name ?? "";
                    if (name.StartsWith(AtlasLoader.SpritePrefix, StringComparison.Ordinal)) { ours++; continue; }
                    if (!TryImage(name, art, out int image) || !art.Sprites.TryGetValue((GmFile, image), out Sprite sprite)) continue;
                    tile.tileImage = sprite;
                    if (heights != null && tile.row >= 0 && tile.row < heights.GetLength(0) && tile.column >= 0 && tile.column < heights.GetLength(1))
                        heights[tile.row, tile.column] = (int)(tile.height * 32f + (sprite.rect.height - 32f) / 2f);
                    TilemapManager.instance.triggerTMTileRefresh(new Vector2Int(mx, my), tile.row, tile.column, false);
                    ours++;
                    Interlocked.Increment(ref Repainted);
                }
        }

        // ================================================================ Put the Vanilla stockpile ground underneath

        private static bool _ground;
        public static volatile string GroundStatus = "";

        /// <summary>Once, as soon as the game graphics are loaded (Unity thread): read the Vanilla ground tile_goods 5–8 and put it
        /// under every own tile image (aligned by the pivots; order of the 4 tile images like Vanilla).</summary>
        private static void InsertGround()
        {
            spriteLoader sl = spriteLoader.instance;
            if (sl == null || !sl.spritesLoaded) return;
            _ground = true;
            try
            {
                var boden = new (Color32[] px, int w, int h, Vector2 pivot)[4];
                for (int k = 0; k < 4; k++)
                {
                    Sprite g = sl.GetGMSprite((global::Enums.GM)GmFile, 5 + k);
                    if (g == null) { GroundStatus = "ground " + (5 + k) + " missing"; CorePlugin.Log.LogWarning("Stack art: Vanilla ground tile_goods " + (5 + k) + " not found – stacks without ground."); return; }
                    boden[k] = (Pixel(g, out int w, out int h), w, h, g.pivot);
                }
                int bilder = 0;
                var texturen = new Dictionary<Texture2D, Color32[]>();
                foreach (Art a in Arts.ToArray())
                {
                    if (a.Sprites == null) continue;
                    foreach (var kv in a.Sprites)
                    {
                        Sprite s = kv.Value;
                        Texture2D tex = s.texture;
                        if (!texturen.TryGetValue(tex, out Color32[] all)) texturen[tex] = all = tex.GetPixels32();
                        var b = boden[((kv.Key.image - a.First) % 4 + 4) % 4];
                        Rect r = s.textureRect;
                        int x0 = (int)r.x, y0 = (int)r.y, w = (int)r.width, h = (int)r.height;
                        int dx = (int)Math.Round(b.pivot.x - s.pivot.x), dy = (int)Math.Round(b.pivot.y - s.pivot.y);
                        for (int y = 0; y < h; y++)
                        {
                            int gy = y + dy;
                            if (gy < 0 || gy >= b.h) continue;
                            for (int x = 0; x < w; x++)
                            {
                                int gx = x + dx;
                                if (gx < 0 || gx >= b.w) continue;
                                int i = (y0 + y) * tex.width + x0 + x;
                                all[i] = Ueber(all[i], b.px[gy * b.w + gx]);
                            }
                        }
                        bilder++;
                    }
                }
                foreach (var kv in texturen) { kv.Key.SetPixels32(kv.Value); kv.Key.Apply(false, false); }
                GroundStatus = "ok " + bilder;
                CorePlugin.Log.LogInfo($"Stack art: Vanilla stockpile ground put under {bilder} tile images ({texturen.Count} textures).");
            }
            catch (Exception e)
            {
                GroundStatus = "exception " + e.GetType().Name;
                CorePlugin.Log.LogError("Stack art: inserting the ground failed – stacks without ground: " + e);
            }
        }

        // Vorn (Stapel) über hinten (Boden), nicht vormultipliziert.
        private static Color32 Ueber(Color32 vorn, Color32 hinten)
        {
            if (vorn.a == 255 || hinten.a == 0) return vorn;
            if (vorn.a == 0) return hinten;
            float fa = vorn.a / 255f, ba = hinten.a / 255f, oa = fa + ba * (1f - fa);
            byte K(byte f, byte b2) => (byte)Mathf.Clamp(Mathf.RoundToInt((f * fa + b2 * ba * (1f - fa)) / oa), 0, 255);
            return new Color32(K(vorn.r, hinten.r), K(vorn.g, hinten.g), K(vorn.b, hinten.b), (byte)Mathf.RoundToInt(oa * 255f));
        }

        // Pixel eines Spiel-Sprites (Textur meist nicht lesbar → über eine RenderTexture kopieren).
        private static Color32[] Pixel(Sprite s, out int w, out int h)
        {
            Rect r = s.textureRect;
            w = (int)r.width; h = (int)r.height;
            Texture2D src = s.texture;
            if (src.isReadable) return ToColor32(src.GetPixels((int)r.x, (int)r.y, w, h));
            RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32);
            RenderTexture vorher = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(r.x, r.y, w, h), 0, 0);
                t.Apply();
                Color32[] px = t.GetPixels32();
                UnityEngine.Object.Destroy(t);
                return px;
            }
            finally { RenderTexture.active = vorher; RenderTexture.ReleaseTemporary(rt); }
        }

        private static Color32[] ToColor32(Color[] c)
        {
            var o = new Color32[c.Length];
            for (int i = 0; i < c.Length; i++) o[i] = c[i];
            return o;
        }

        private static bool TryImage(string name, Art art, out int image)
        {
            image = 0;
            if (!name.StartsWith(Group + " ", StringComparison.Ordinal)) return false;
            string rest = name.Substring(Group.Length + 1).Trim().TrimEnd('x');
            return int.TryParse(rest, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out image) &&
                   image >= art.First && image < art.First + art.Count;
        }
    }
}
