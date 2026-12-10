// BienenstockGrafik – Platzhaltergrafik für den Bienenstock (STRUCT_BEE_HIVE 102).
//
// Der Bienenstock zeichnet nativ mit den Kachelbildern der Holzfällerhütte (GM 7 = tile_buildings2, Bilder 1..9,
// Tabellen 0x2E7AF0/0x2E7CB0). Diese Bilder auszutauschen würde jeden echten Holzfäller mit verändern. Darum meldet
// diese Datei ein APIShared-Kachelpaket (LordVariantPackage.CreateForTiles) an, das nur Kacheln ersetzt, deren
// Gebäude vom Typ 102 ist; Holzfäller und alle anderen Gebäude bleiben Vanilla. Gezeichnet wird über die geteilte
// Paint-Stelle TileGraphic (nur VisibleTile; die Bau-/Trefferreferenz bleibt unangetastet), nichts Natives.
//
// Atlas: Grafik\Bienenstock\atlas.png + atlas.json (Script-Extender-Atlasformat, Frames "tile_buildings2 1".."9"),
// erzeugt mit <script> (Quelle steht in quelle.txt je Ordner). Aktiv: Grafik\Bienenstock =
// bienenstock_r2_a.jpg waagrecht gespiegelt (Schatten nach rechts wie im Spiel). Weitere Ordner zum Vergleich über
// [Grafik] Atlas: Bienenstock_r2_b, Bienenstock_runde1 (Runde 1 gebäudefüllend), Bienenstock_grundstueck (Runde 1 klein).
// Schalter: [Grafik] Platzhalter (Standard an). Nur bei Kachelgroesse 3 (die Bilder sind 3x3 geschnitten).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using APIShared;
using APIShared.Presentation;
using BepInEx.Configuration;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class BienenstockGrafik
    {
        private const string Gruppe = "tile_buildings2";
        private const int GmDatei = 7;          // tile_buildings2
        private const int ErstesBild = 1;       // Basisbild Typ 102 (Holzfäller), fertig = Bilder 1..9
        private const int Kacheln = 3;
        private const string PaketName = "bienenstock-platzhalter";

        /// <summary>Aus Plugin.Awake (Unity-Thread). Bindet [Grafik] Platzhalter und meldet das Kachelpaket an.</summary>
        internal static void Registrieren(ConfigFile config, string ownerGuid, string pluginDll, int kachelgroesse)
        {
            ConfigEntry<bool> an = config.Bind("Graphics", "Beehive", true,
                "Own graphic (bee house with straw skeps) for beehives instead of the woodcutter's hut. Replaces only tiles of " +
                "beehives (type 102), real woodcutters stay. Presentation only. Only with Beehive.TileSize = 3. Restart needed.");
            if (!an.Value)
            {
                Plugin.Log.LogInfo("Grafik.Platzhalter aus – Bienenstock zeichnet als Holzfällerhütte.");
                return;
            }
            var atlasWahl = new { Value = "Bienenstock" };   // Grafik\Bienenstock
            if (kachelgroesse != Kacheln)
            {
                Plugin.Log.LogInfo($"Grafik.Platzhalter: Kachelgroesse {kachelgroesse} ≠ 3 – Platzhaltergrafik nicht angemeldet (Atlas ist 3x3).");
                return;
            }
            try
            {
                string ordner = Path.Combine(Path.GetDirectoryName(pluginDll) ?? "", "Grafik", atlasWahl.Value);
                Dictionary<(int file, int image), Sprite> sprites = AtlasLaden(ordner, out string fehler);
                if (sprites == null)
                {
                    Plugin.Log.LogWarning("Grafik.Platzhalter: Atlas nicht geladen (" + fehler + ") – Bienenstock bleibt Holzfällerhütte.");
                    return;
                }
                LordVariantPackage paket = LordVariantPackage.CreateForTiles(PaketName, IstBienenstock, sprites);
                if (LordGraphicVariants.TryRegister(ownerGuid, paket, out string grund))
                    Plugin.Log.LogInfo($"Grafik.Platzhalter: Atlas {atlasWahl.Value}, {sprites.Count} Kachelbilder für Typ 102 angemeldet" +
                                       (grund.Length > 0 ? " (Hinweise: " + grund + ")." : "."));
                else
                    Plugin.Log.LogWarning("Grafik.Platzhalter NICHT angemeldet: " + grund);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Grafik.Platzhalter: Ausnahme beim Anmelden – Bienenstock bleibt Holzfällerhütte: " + e);
            }
        }

        // Läuft im Paint (Unity-Thread): nur ein Wertvergleich.
        private static bool IstBienenstock(WorldTileInfo tile) => tile.BuildingType == eStructs.STRUCT_BEE_HIVE;

        private static Dictionary<(int file, int image), Sprite> AtlasLaden(string ordner, out string fehler) =>
            AtlasLadenBereich(ordner, Gruppe, GmDatei, ErstesBild, Kacheln * Kacheln, "BienenstockDE_Platzhalter", out fehler);

        /// <summary>Lädt atlas.png/atlas.json (Script-Extender-Format) und liefert genau die Bilder
        /// <paramref name="erstes"/> … erstes+anzahl−1 der Gruppe als (GM-Datei, Bild) → Sprite; sonst null.
        /// Bildnummer = Slot im GM-Sprite-Table (gilt für alle Gruppen außer tile_sea_shore).</summary>
        internal static Dictionary<(int file, int image), Sprite> AtlasLadenBereich(string ordner, string gruppe, int gmDatei,
            int erstes, int anzahl, string texturName, out string fehler)
        {
            string png = Path.Combine(ordner, "atlas.png"), json = Path.Combine(ordner, "atlas.json");
            if (!File.Exists(png) || !File.Exists(json)) { fehler = "fehlt: " + ordner; return null; }
            // Eigener kleiner Leser statt JsonUtility (lieferte im Spiel keine Frames, 03.12.2026). ReadAllText entfernt ein BOM.
            List<AtlasFrame> frames = AtlasJsonLesen(File.ReadAllText(json), out float ppuDatei);
            Plugin.Log.LogInfo($"Grafik.Platzhalter: {json} – {frames.Count} Frames gelesen, pixelsPerUnit {ppuDatei}.");
            if (frames.Count == 0) { fehler = "atlas.json ohne lesbare Frames"; return null; }

            var textur = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                name = texturName,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave   // lebt für den ganzen Prozess (Paket hält nur Verweise)
            };
            if (!ImageConversion.LoadImage(textur, File.ReadAllBytes(png)))
            {
                UnityEngine.Object.Destroy(textur);
                fehler = "atlas.png nicht lesbar";
                return null;
            }
            float ppu = ppuDatei > 0 ? ppuDatei : 64f;
            var erg = new Dictionary<(int file, int image), Sprite>();
            foreach (AtlasFrame f in frames)
            {
                if (!f.Name.StartsWith(gruppe + " ", StringComparison.Ordinal)) continue;
                if (!int.TryParse(f.Name.Substring(gruppe.Length + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bild)) continue;
                if (bild < erstes || bild >= erstes + anzahl) continue;   // nur der verlangte Bildbereich
                Rect rect = f.Rect;
                if (rect.width <= 0 || rect.height <= 0 || rect.xMax > textur.width || rect.yMax > textur.height) continue;
                Vector2 pivot = f.Pivot;
                Sprite s = Sprite.Create(textur, rect, pivot, ppu, 0, SpriteMeshType.FullRect);
                s.name = "BienenstockDE " + f.Name;
                s.hideFlags = HideFlags.HideAndDontSave;
                erg[(gmDatei, bild)] = s;   // Bildnummer = Slot im GM-Sprite-Table
            }
            if (erg.Count != anzahl)
            {
                fehler = $"nur {erg.Count} von {anzahl} Kachelbildern im Atlas";
                foreach (Sprite s in erg.Values) UnityEngine.Object.Destroy(s);
                UnityEngine.Object.Destroy(textur);
                return null;
            }
            fehler = "";
            return erg;
        }

        internal readonly struct AtlasFrame
        {
            public AtlasFrame(string name, Rect rect, Vector2 pivot) { Name = name; Rect = rect; Pivot = pivot; }
            public string Name { get; }
            public Rect Rect { get; }
            public Vector2 Pivot { get; }
        }

        private static readonly Regex FrameMuster = new Regex(
            @"""name""\s*:\s*""(?<name>[^""]*)""\s*,\s*""rect""\s*:\s*\{(?<rect>[^}]*)\}(?:\s*,\s*""pivot""\s*:\s*\{(?<pivot>[^}]*)\})?",
            RegexOptions.CultureInvariant);
        private static readonly Regex ZahlMuster = new Regex(
            @"""(?<k>[a-zA-Z]+)""\s*:\s*(?<v>-?[0-9]+(?:\.[0-9]+)?(?:[eE][-+]?[0-9]+)?)", RegexOptions.CultureInvariant);

        /// <summary>Liest das Script-Extender-Atlasformat (pixelsPerUnit, frames[] mit name/rect/pivot) so, wie
        /// <script> es schreibt: Felder in der Reihenfolge name, rect, pivot.</summary>
        internal static List<AtlasFrame> AtlasJsonLesen(string text, out float pixelsPerUnit)
        {
            pixelsPerUnit = 64f;
            var erg = new List<AtlasFrame>();
            if (string.IsNullOrEmpty(text)) return erg;
            Match ppu = Regex.Match(text, @"""pixelsPerUnit""\s*:\s*(?<v>[0-9]+(?:\.[0-9]+)?)");
            if (ppu.Success) pixelsPerUnit = float.Parse(ppu.Groups["v"].Value, CultureInfo.InvariantCulture);
            foreach (Match m in FrameMuster.Matches(text))
            {
                Dictionary<string, float> r = Zahlen(m.Groups["rect"].Value);
                if (!r.TryGetValue("x", out float x) || !r.TryGetValue("y", out float y) ||
                    !r.TryGetValue("w", out float w) || !r.TryGetValue("h", out float h)) continue;
                Dictionary<string, float> p = Zahlen(m.Groups["pivot"].Success ? m.Groups["pivot"].Value : "");
                var pivot = new Vector2(p.TryGetValue("x", out float px) ? px : 0.5f, p.TryGetValue("y", out float py) ? py : 0.5f);
                erg.Add(new AtlasFrame(m.Groups["name"].Value, new Rect(x, y, w, h), pivot));
            }
            return erg;
        }

        private static Dictionary<string, float> Zahlen(string block)
        {
            var d = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (Match m in ZahlMuster.Matches(block))
                d[m.Groups["k"].Value] = float.Parse(m.Groups["v"].Value, CultureInfo.InvariantCulture);
            return d;
        }
    }
}
