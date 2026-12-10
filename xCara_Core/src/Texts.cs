// Visible texts of the xCara mods in German and English (xCara Core).
//
// Every mod ships Localization\de.txt and Localization\en.txt (UTF-8, "key=value" per line, '#' comments, "\n" = line break,
// {0} {1} … placeholders) and loads them in Awake with Texts.Load. The Script Extender's mod localisation only overrides game
// text keys (crusader.txt format), so the mods use their own tables. Language: Core config [General] Language = auto|de|en;
// auto follows the game language of the Script Extender (German → de, everything else → en). Missing key → English → key.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SHCDESE.API;

namespace xCara.Core
{
    public static class Texts
    {
        private static readonly Dictionary<string, string> De = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> En = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>auto, de or en (Core config).</summary>
        public static string Setting = "auto";

        /// <summary>Awake: load &lt;folder&gt;\de.txt and en.txt (missing files are logged).</summary>
        public static void Load(string folder)
        {
            Read(Path.Combine(folder ?? "", "de.txt"), De);
            Read(Path.Combine(folder ?? "", "en.txt"), En);
        }

        private static void Read(string path, Dictionary<string, string> into)
        {
            try
            {
                if (!File.Exists(path)) { CorePlugin.Log?.LogWarning("Texts: file missing: " + path); return; }
                int n = 0;
                lock (into)
                    foreach (string raw in File.ReadAllLines(path))
                    {
                        string line = raw.TrimStart('﻿');
                        if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        into[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim().Replace("\\n", "\n");
                        n++;
                    }
                CorePlugin.Log?.LogInfo($"Texts: {n} entries from {path}.");
            }
            catch (Exception e) { CorePlugin.Log?.LogWarning("Texts: " + path + ": " + e.Message); }
        }

        /// <summary>Current language: "de" or "en".</summary>
        public static string Language
        {
            get
            {
                string s = (Setting ?? "auto").Trim().ToLowerInvariant();
                if (s == "de" || s == "en") return s;
                string game = null;
                try { game = GameAssetManagerAPI.Instance.CurrentLanguage; } catch { }
                game = (game ?? "").ToLowerInvariant();
                return game.StartsWith("de", StringComparison.Ordinal) || game.Contains("german") || game.Contains("deutsch") ? "de" : "en";
            }
        }

        public static string Get(string key)
        {
            Dictionary<string, string> first = Language == "de" ? De : En;
            lock (first) if (first.TryGetValue(key, out string v)) return v;
            lock (En) if (En.TryGetValue(key, out string e)) return e;
            return key;
        }

        public static string Format(string key, params object[] args)
        {
            try { return string.Format(CultureInfo.InvariantCulture, Get(key), args); }
            catch { return Get(key); }
        }
    }
}
