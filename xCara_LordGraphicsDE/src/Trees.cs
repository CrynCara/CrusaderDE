// Stronghold trees and shrubs on the land of European AI lords (oak, pine, birch instead of palms).
// APIShared LordGraphicVariants supports no foliage files and resolves no area for objects, so this is an own registration
// at the paint site OrgLayer (GameMap.addUpdateOrg). The images are in Crusader numbering under
// Trees\<group>\atlas.png + atlas_m.png (foliage mask) + atlas.json. In the outer transition (ground steps 1..3) the choice
// is made per tree, so that palms and broadleaf trees mix. Game image N is sprite N-1 of the group. Display only, the game state is not touched.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using APIShared.Presentation;
using UnityEngine;

namespace xCara.LordGraphicsDE
{
    internal static class Trees
    {
        private const int Order = 95;
        private static readonly Dictionary<string, int> Groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "Tree_Oak", (int)Enums.GM.GM_TREE_OAK }, { "tree_pine", (int)Enums.GM.GM_TREE_PINE },
            { "Tree_Chestnut", (int)Enums.GM.GM_TREE_CHESTNUT }, { "tree_birch", (int)Enums.GM.GM_TREE_BIRCH },
            { "tree_apple", (int)Enums.GM.GM_TREE_APPLE }, { "tree_shrub1", (int)Enums.GM.GM_TREE_SHRUB1 },
            { "tree_shrub2", (int)Enums.GM.GM_TREE_SHRUB2 },
            { "tree_cactii", (int)Enums.GM.GM_TREE_CACTII }       // no mask: the game draws cacti with the plain material
        };
        private static readonly Dictionary<long, Sprite> Images = new Dictionary<long, Sprite>();
        private static readonly Dictionary<int, Texture2D> Masks = new Dictionary<int, Texture2D>();
        private static readonly Dictionary<int, Material> Materials = new Dictionary<int, Material>();
        private static readonly FieldInfo OrgsField = typeof(GameMap).GetField("orgs", BindingFlags.Instance | BindingFlags.NonPublic);
        private static GameMap _mapOf;
        private static Dictionary<int, Org> _orgs;
        private static int _errors, _replaced;

        internal static void Register(string folder)
        {
            if (OrgsField == null) { Plugin.Log.LogWarning("Trees off: GameMap.orgs not found."); return; }
            var files = new List<int>();
            foreach (var group in Groups)
            {
                try { if (Load(Path.Combine(folder, group.Key), group.Value)) files.Add(group.Value); }
                catch (Exception e) { Plugin.Log.LogWarning("Trees: " + group.Key + ": " + e.Message); }
            }
            if (files.Count == 0) { Plugin.Log.LogInfo("Trees: no images under " + folder + "."); return; }
            if (!PaintEvents.TryRegisterLayer(PaintLayer.Org, Plugin.Guid, "trees", OnTree, out string reason, Order, files.ToArray()))
                Plugin.Log.LogWarning("Trees not registered: " + reason);
            else
                Plugin.Log.LogInfo($"Trees registered: {files.Count} groups, {Images.Count} images.");
        }

        private static long Key(int file, int nr) => ((long)file << 32) | (uint)nr;

        private static bool Load(string folder, int file)
        {
            var sprites = Textures.LoadAtlas(folder, "LordTree_" + file, out _);
            if (sprites.Count == 0) return false;
            string mask = Path.Combine(folder, "atlas_m.png");
            if (File.Exists(mask)) Masks[file] = Textures.Load(mask, "LordTreeMask_" + file) ?? throw new InvalidDataException(mask + " not readable");
            foreach (var s in sprites) Images[Key(file, s.Key)] = s.Value;
            return true;
        }

        // The game's foliage material with our mask (the game has one material for all trees, the mask belongs to the atlas).
        private static Material MaterialFor(int file)
        {
            if (Materials.TryGetValue(file, out Material m) && m != null) return m;
            Material template = spriteLoader.instance.GetGMMaterial((Enums.GM)file, 0, 0, out _, 0);
            if (template == null) return null;
            m = new Material(template) { name = "LordTreeFoliage_" + file, hideFlags = HideFlags.HideAndDontSave };
            m.SetTexture("_TeamMask", Masks[file]);
            Materials[file] = m;
            return m;
        }

        private static void OnTree(ref LayerPaint paint)
        {
            try
            {
                // The game counts tree images from 1, the sprites (Tree_Oak-0 .. -147) and so the atlas from 0.
                if (!Images.TryGetValue(Key(paint.File, paint.Image - 1), out Sprite image)) return;
                if (!Palisade.GameTile(paint.X, paint.Y, out int x, out int y)) return;
                int step = Ground.Step(x, y);
                if (step == 0) return;
                // threshold 1..4 per tree: a mixed wood in the outer transition, all trees from step 4 on
                uint h = unchecked((uint)paint.ObjectId * 2654435761u);
                if (step < 1 + (int)((h >> 16) % 4)) return;
                GameMap map = paint.Map;
                if (map is null) return;
                if (!ReferenceEquals(map, _mapOf)) { _orgs = OrgsField.GetValue(map) as Dictionary<int, Org>; _mapOf = map; }
                if (_orgs == null || !_orgs.TryGetValue(paint.ObjectId, out Org org) || org == null) return;
                SpriteRenderer r = org.sprRenderer;
                if (r == null || ReferenceEquals(r.sprite, image)) return;
                Material material = Masks.ContainsKey(paint.File) ? MaterialFor(paint.File) : r.sharedMaterial;
                if (material == null || !paint.TryClaim()) return;
                r.sprite = image;
                if (!ReferenceEquals(r.sharedMaterial, material)) r.sharedMaterial = material;
                if (_replaced++ == 0) Plugin.Log.LogInfo("Trees: first tree replaced (file " + paint.File + ", image " + paint.Image + ").");
            }
            catch (Exception e)
            {
                if (_errors++ < 5) Plugin.Log.LogWarning("Trees: " + e.Message);
            }
        }
    }
}
