// Atlas loader for own tile art (xCara Core): atlas.png + atlas.json in the Script Extender format → sprites per
// (GM file, image). Own small reader instead of JsonUtility (returned no frames in the game, BienenstockDE 03.12.2026).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace xCara.Core
{
    public static class AtlasLoader
    {
        /// <summary>Sprite name prefix of all own tile images ("xCara " + frame name).</summary>
        public const string SpritePrefix = "xCara ";

        /// <summary>Loads atlas.png/atlas.json from <paramref name="folder"/> and returns exactly the images
        /// <paramref name="first"/> … first+count−1 of the group as (GM file, image) → sprite; otherwise null.
        /// Image number = slot in the GM sprite table (true for every group except tile_sea_shore).</summary>
        public static Dictionary<(int file, int image), Sprite> LoadRange(string folder, string group, int gmFile,
            int first, int count, string textureName, out string error)
        {
            string png = Path.Combine(folder, "atlas.png"), json = Path.Combine(folder, "atlas.json");
            if (!File.Exists(png) || !File.Exists(json)) { error = "missing: " + folder; return null; }
            List<Frame> frames = ReadJson(File.ReadAllText(json), out float ppuFile);
            if (frames.Count == 0) { error = "atlas.json without readable frames"; return null; }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                name = textureName,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave   // lives for the whole process (the package only holds references)
            };
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(png)))
            {
                UnityEngine.Object.Destroy(texture);
                error = "atlas.png not readable";
                return null;
            }
            float ppu = ppuFile > 0 ? ppuFile : 64f;
            var result = new Dictionary<(int file, int image), Sprite>();
            foreach (Frame f in frames)
            {
                if (!f.Name.StartsWith(group + " ", StringComparison.Ordinal)) continue;
                if (!int.TryParse(f.Name.Substring(group.Length + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int image)) continue;
                if (image < first || image >= first + count) continue;
                Rect rect = f.Rect;
                if (rect.width <= 0 || rect.height <= 0 || rect.xMax > texture.width || rect.yMax > texture.height) continue;
                Sprite s = Sprite.Create(texture, rect, f.Pivot, ppu, 0, SpriteMeshType.FullRect);
                s.name = SpritePrefix + f.Name;
                s.hideFlags = HideFlags.HideAndDontSave;
                result[(gmFile, image)] = s;
            }
            if (result.Count != count)
            {
                error = $"only {result.Count} of {count} tile images in the atlas";
                foreach (Sprite s in result.Values) UnityEngine.Object.Destroy(s);
                UnityEngine.Object.Destroy(texture);
                return null;
            }
            error = "";
            return result;
        }

        private readonly struct Frame
        {
            public Frame(string name, Rect rect, Vector2 pivot) { Name = name; Rect = rect; Pivot = pivot; }
            public string Name { get; }
            public Rect Rect { get; }
            public Vector2 Pivot { get; }
        }

        private static readonly Regex FramePattern = new Regex(
            @"""name""\s*:\s*""(?<name>[^""]*)""\s*,\s*""rect""\s*:\s*\{(?<rect>[^}]*)\}(?:\s*,\s*""pivot""\s*:\s*\{(?<pivot>[^}]*)\})?",
            RegexOptions.CultureInvariant);
        private static readonly Regex NumberPattern = new Regex(
            @"""(?<k>[a-zA-Z]+)""\s*:\s*(?<v>-?[0-9]+(?:\.[0-9]+)?(?:[eE][-+]?[0-9]+)?)", RegexOptions.CultureInvariant);

        private static List<Frame> ReadJson(string text, out float pixelsPerUnit)
        {
            pixelsPerUnit = 64f;
            var result = new List<Frame>();
            if (string.IsNullOrEmpty(text)) return result;
            Match ppu = Regex.Match(text, @"""pixelsPerUnit""\s*:\s*(?<v>[0-9]+(?:\.[0-9]+)?)");
            if (ppu.Success) pixelsPerUnit = float.Parse(ppu.Groups["v"].Value, CultureInfo.InvariantCulture);
            foreach (Match m in FramePattern.Matches(text))
            {
                Dictionary<string, float> r = Numbers(m.Groups["rect"].Value);
                if (!r.TryGetValue("x", out float x) || !r.TryGetValue("y", out float y) ||
                    !r.TryGetValue("w", out float w) || !r.TryGetValue("h", out float h)) continue;
                Dictionary<string, float> p = Numbers(m.Groups["pivot"].Success ? m.Groups["pivot"].Value : "");
                var pivot = new Vector2(p.TryGetValue("x", out float px) ? px : 0.5f, p.TryGetValue("y", out float py) ? py : 0.5f);
                result.Add(new Frame(m.Groups["name"].Value, new Rect(x, y, w, h), pivot));
            }
            return result;
        }

        private static Dictionary<string, float> Numbers(string block)
        {
            var d = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (Match m in NumberPattern.Matches(block))
                d[m.Groups["k"].Value] = float.Parse(m.Groups["v"].Value, CultureInfo.InvariantCulture);
            return d;
        }
    }
}
