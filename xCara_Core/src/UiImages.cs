// Own UI images (xCara Core): build-menu buttons and goods symbols instead of the Vanilla placeholders. Each mod ships its
// PNGs (<mod>\Grafik\UI\knoepfe\<name>.png = normal, <name>_hover.png = hover/pressed, like Vanilla Sprite1/Sprite2; disabled
// shows Sprite1 half transparent) and registers them here. Missing image → the XAML placeholder stays. Presentation only, local.
using System;
using System.Collections.Generic;
using System.IO;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using Path = System.IO.Path;
using TextureFormat = UnityEngine.TextureFormat;
using UnityEngine;

namespace xCara.Core
{
    public static class UiImages
    {
        private static readonly Dictionary<string, string> Buttons = new Dictionary<string, string>(StringComparer.Ordinal);   // XAML name → file base
        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.Ordinal);
        private static readonly HashSet<string> Missing = new HashSet<string>(StringComparer.Ordinal);
        private static object _buttonHud;
        private static bool _installed;
        public static volatile int ButtonsSet;

        /// <summary>Awake: image of an XAML build button (folder = the mod's Grafik\UI\knoepfe, name without .png).</summary>
        public static void RegisterButton(string xamlName, string folder, string image)
        {
            lock (Buttons) Buttons[xamlName] = Path.Combine(folder ?? "", image);
            _buttonHud = null;   // set again at the next SetupNewBuildScreen
            if (_installed) return;
            _installed = true;
            new Harmony(CorePlugin.Guid + ".ui-images").Patch(AccessTools.Method(typeof(HUD_Main), nameof(HUD_Main.SetupNewBuildScreen)),
                prefix: new HarmonyMethod(typeof(UiImages), nameof(SetupPrefix)));
        }

        /// <summary>Image from a PNG file without extension (Unity thread), null if missing.</summary>
        public static ImageSource Load(string fileBase)
        {
            if (string.IsNullOrEmpty(fileBase)) return null;
            if (Cache.TryGetValue(fileBase, out ImageSource s)) return s;
            if (Missing.Contains(fileBase)) return null;
            string path = fileBase + ".png";
            try
            {
                if (!File.Exists(path)) { Missing.Add(fileBase); CorePlugin.Log.LogWarning("UI image missing: " + path + " – Vanilla placeholder stays."); return null; }
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "xCara " + Path.GetFileName(fileBase), filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path))) { Missing.Add(fileBase); CorePlugin.Log.LogWarning("UI image not readable: " + path); return null; }
                s = new TextureSource(tex);
                Cache[fileBase] = s;
                return s;
            }
            catch (Exception e)
            {
                Missing.Add(fileBase);
                CorePlugin.Log.LogWarning("UI image " + path + ": " + e.Message);
                return null;
            }
        }

        /// <summary>Set Sprite1/Sprite2 of a button-like element from &lt;fileBase&gt;.png and &lt;fileBase&gt;_hover.png.</summary>
        public static bool Apply(DependencyObject o, string fileBase)
        {
            ImageSource normal = Load(fileBase), hover = Load(fileBase + "_hover") ?? normal;
            if (o == null || normal == null) return false;
            o.SetValue(PropEx.Sprite1Property, normal);
            o.SetValue(PropEx.Sprite2Property, hover);
            return true;
        }

        private static void SetupPrefix(HUD_Main __instance)
        {
            if (__instance == null || ReferenceEquals(__instance, _buttonHud)) return;
            _buttonHud = __instance;
            int n = 0, all;
            try
            {
                KeyValuePair<string, string>[] list;
                lock (Buttons) { list = new KeyValuePair<string, string>[Buttons.Count]; ((ICollection<KeyValuePair<string, string>>)Buttons).CopyTo(list, 0); }
                all = list.Length;
                foreach (var kv in list) if (Apply(__instance.FindName(kv.Key) as DependencyObject, kv.Value)) n++;
            }
            catch (Exception e) { CorePlugin.Log.LogWarning("Build-menu images: " + e.Message); return; }
            ButtonsSet = n;
            CorePlugin.Log.LogInfo($"Build-menu images: {n}/{all} own button images set.");
        }
    }
}
