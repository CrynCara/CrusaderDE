// Atlas textures of the ground and the trees: a BC7 DDS when an atlas.dds lies next to the PNG and is not older than it
// (Script Extender loader, a quarter of the video memory), otherwise the PNG uncompressed (RGBA32).
// Atlas files: atlas.json in the fixed form the converter writes ("name", "rect", "pivot" per frame).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SHCDESE.Extensions;
using UnityEngine;

namespace xCara.LordGraphicsDE
{
    internal static class Textures
    {
        internal static int FromDds, FromPng;

        internal static Texture2D Load(string png, string name)
        {
            string dds = Path.ChangeExtension(png, ".dds");
            Texture2D t = null;
            if (File.Exists(dds))
            {
                if (File.Exists(png) && File.GetLastWriteTimeUtc(dds) < File.GetLastWriteTimeUtc(png))
                    Plugin.Log.LogWarning("Textures: " + dds + " is older than the PNG, using the PNG (run the converter again).");
                else
                {
                    try { t = TextureExtensions.LoadDds(File.ReadAllBytes(dds)); }
                    catch (Exception e) { Plugin.Log.LogWarning("Textures: " + dds + ": " + e.Message); }
                    if (t is null) Plugin.Log.LogWarning("Textures: " + dds + " not readable, using the PNG.");
                    else FromDds++;
                }
            }
            if (t is null)
            {
                if (!File.Exists(png)) return null;
                t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(t, File.ReadAllBytes(png), true)) { UnityEngine.Object.Destroy(t); return null; }
                FromPng++;
            }
            t.name = name;
            t.wrapMode = TextureWrapMode.Clamp;
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        // JsonUtility does not fill nested classes from plugins: read the fixed form of atlas.json with a pattern.
        private static readonly Regex FrameRegex = new Regex(@"""name""\s*:\s*""[^""]*?(\d+)""\s*,\s*""rect""\s*:\s*\{([^}]*)\}\s*,\s*""pivot""\s*:\s*\{([^}]*)\}");
        private static readonly Regex ValueRegex = new Regex(@"""([xywh])""\s*:\s*([-0-9.eE+]+)");

        /// <summary>Sprites of an atlas folder (atlas.png/.dds + atlas.json) by picture number; empty if the folder is missing.</summary>
        internal static Dictionary<int, Sprite> LoadAtlas(string folder, string name, out Texture2D texture)
        {
            var sprites = new Dictionary<int, Sprite>();
            texture = null;
            string png = Path.Combine(folder, "atlas.png"), json = Path.Combine(folder, "atlas.json");
            if (!File.Exists(png) || !File.Exists(json)) return sprites;
            texture = Load(png, name) ?? throw new InvalidDataException(png + " not readable");
            foreach (Match m in FrameRegex.Matches(File.ReadAllText(json)))
            {
                int nr = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                Dictionary<string, float> r = Values(m.Groups[2].Value), p = Values(m.Groups[3].Value);
                var sprite = Sprite.Create(texture, new Rect(r["x"], r["y"], r["w"], r["h"]), new Vector2(p["x"], p["y"]), 64f, 0, SpriteMeshType.FullRect);
                sprite.hideFlags = HideFlags.HideAndDontSave;
                sprites[nr] = sprite;
            }
            return sprites;
        }

        private static Dictionary<string, float> Values(string text)
        {
            var v = new Dictionary<string, float>();
            foreach (Match m in ValueRegex.Matches(text)) v[m.Groups[1].Value] = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return v;
        }
    }
}
