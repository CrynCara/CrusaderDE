// Kerzenzieher (0.6.0) – Platzhaltergrafik nur für markierte Brauereien.
//
// Die Brauerei zeichnet nativ mit tile_workshops (GM 8), Bilder 865–1152 (18 Blöcke à 4x4). Ausgetauscht wird nur,
// wenn das Gebäude der Kachel ein Kerzenzieher ist – Auswahl nach Gebäude-ID, nicht nach Typ: APIShared-Kachelpaket
// (LordVariantPackage.CreateForTiles) mit einem Prädikat, das die vom Simulations-Tick veröffentlichte Tabelle
// (GlobalId je Gebäude-ID, Kerzen.IsCandleMaker) ohne Sperre liest und die lebende GlobalId vergleicht.
// Unmarkierte Brauereien (auch KI) bleiben Vanilla. Brauerei-Animationen (anim_*) bleiben die der Brauerei.
//
// Bauvorschau: eigene TileGraphic-Paint-Registrierung (APIShared PaintEvents, Datei 8): solange der lokale Kerzen-Modus
// an ist, ersetzt sie sichtbare Kacheln (Pass VisibleTile) der Bilder 865–1152, auf denen noch KEIN Gebäude steht
// (= die Vorschau unter dem Mauszeiger). Echte Brauereien haben eine Gebäude-ID und bleiben unberührt. Im Spiel noch
// nicht geprüft (Abnahme-Liste); greift sie nicht, zeigt die Vorschau einfach die Brauerei.
//
// Atlas: Grafik\Kerzenzieher\atlas.png + atlas.json (seit 08.12.2026 Kopie von grafik\platzhalter\kerzenzieher_crusader\tile_workshops,
// Variante kerzenzieher_r2_b, <script>). Nur Darstellung, nicht synchronisiert.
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
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class KerzenGrafik
    {
        internal const string Gruppe = "tile_workshops";
        internal const int GmDatei = 8;
        internal const int ErstesBild = 865, Anzahl = 288;   // Brauerei-Blöcke 865..1152
        private const string PaketName = "kerzenzieher-platzhalter";

        private static Dictionary<(int file, int image), Sprite> _sprites;
        private static volatile bool _preview;

        // ---- Diagnose
        internal static volatile bool ArtRegistered, PreviewRegistered;
        internal static volatile int ArtFrames;
        internal static long PreviewPaints;

        /// <summary>Awake (Unity-Thread), wie BienenstockGrafik: lädt den Atlas und meldet das Kachelpaket an.</summary>
        internal static void Registrieren(string ownerGuid, string pluginDll, bool vorschau)
        {
            try
            {
                string ordner = CorePlugin.StyleFolder(Path.GetDirectoryName(pluginDll) ?? "", "Kerzenzieher");   // xCara Core Graphics.BuildingStyle
                _sprites = BienenstockGrafik.AtlasLadenBereich(ordner, Gruppe, GmDatei, ErstesBild, Anzahl, "BienenstockDE_Kerzenzieher", out string fehler);
                if (_sprites == null)
                {
                    Plugin.Log.LogWarning("Kerzenzieher-Grafik: Atlas nicht geladen (" + fehler + ") – Kerzenzieher zeichnet als Brauerei.");
                    return;
                }
                ArtFrames = _sprites.Count;
                LordVariantPackage paket = LordVariantPackage.CreateForTiles(PaketName, IstKerzenzieher, _sprites);
                if (LordGraphicVariants.TryRegister(ownerGuid, paket, out string grund))
                {
                    ArtRegistered = true;
                    Plugin.Log.LogInfo($"Kerzenzieher-Grafik: {_sprites.Count} Kachelbilder (tile_workshops {ErstesBild}–{ErstesBild + Anzahl - 1}) " +
                                       "nur für markierte Brauereien angemeldet" + (grund.Length > 0 ? " (Hinweise: " + grund + ")." : "."));
                }
                else Plugin.Log.LogWarning("Kerzenzieher-Grafik NICHT angemeldet: " + grund);
                _preview = vorschau;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Kerzenzieher-Grafik: Ausnahme beim Anmelden – Kerzenzieher zeichnet als Brauerei: " + e);
            }
        }

        /// <summary>Nach APIShared-Bereitschaft (Unity): Vorschau-Registrierung (nur mit geladenem Atlas).</summary>
        internal static void VorschauRegistrieren(string ownerGuid)
        {
            if (!_preview || _sprites == null) return;
            try
            {
                if (!PaintEvents.TryEnableTileGraphicPass(out string grund))
                {
                    Plugin.Log.LogWarning("Kerzenzieher-Vorschau: Kachel-Pass nicht verfügbar (" + grund + ") – Vorschau zeigt die Brauerei.");
                    return;
                }
                if (PaintEvents.TryRegisterTileGraphic(ownerGuid, "candle-maker-preview", OnTile, out grund, 0, new[] { GmDatei }))
                {
                    PreviewRegistered = true;
                    Plugin.Log.LogInfo("Kerzenzieher-Vorschau registriert (TileGraphic, Datei 8, nur im Kerzen-Modus auf Kacheln ohne Gebäude).");
                }
                else Plugin.Log.LogWarning("Kerzenzieher-Vorschau NICHT registriert: " + grund);
            }
            catch (Exception e) { Plugin.Log.LogError("Kerzenzieher-Vorschau: Ausnahme: " + e); }
        }

        // ================================================================ Nachmalen nach der Markierung (0.6.2)
        //
        // Lauf 2 (K3): zwei Kerzenzieher nebeneinander, der rechte blieb Brauerei. Ursache: das Spiel malt eine Kachel nur,
        // wenn die native Seite sie als geändert meldet (GameMap.processTestMap). Die Markierung kommt Ticks nach dem Bau;
        // wurden die Kacheln danach nicht mehr nativ geändert (Bau fertig), blieb das Vanilla-Bild stehen. Der linke wurde
        // zufällig neu gemalt (Bauphase/Nachbar). Darum: jede neu veröffentlichte Gebäude-ID wird auf dem Unity-Thread
        // einmal nachgemalt – sichtbares Bild (tileImage) der Kacheln dieses Gebäudes durch unser Bild ersetzen (gleiche
        // Bildnummer, aus dem Sprite-Namen "tile_workshops N"), Höhenkarte wie processTestMap nachführen und
        // TilemapManager.triggerTMTileRefresh. Das Konstruktionsbild (Trefferprüfung) bleibt unangetastet.
        // Nur Darstellung; ab dem nächsten nativen Neumalen gilt ohnehin wieder das Kachelpaket.

        private static int[] _lastIds = new int[0];
        private static readonly HashSet<int> Pending = new HashSet<int>();
        private static float _nextCheck;
        private static readonly Dictionary<int, (int Tiles, int Ours)> ArtState = new Dictionary<int, (int, int)>();
        private static volatile string _artStatus = "";
        internal static long Repainted;
        private static readonly AccessTools.FieldRef<GameMap, int[,]> PixelHeights = TryField();

        private static AccessTools.FieldRef<GameMap, int[,]> TryField()
        {
            try { return AccessTools.FieldRefAccess<GameMap, int[,]>("pixelHeightMap"); } catch { return null; }
        }

        /// <summary>Jedes Bild (Plugin.Update): neue Kerzenzieher nachmalen; je Sekunde den Malzustand prüfen.</summary>
        internal static void Poll()
        {
            if (_sprites == null || !ArtRegistered) return;
            try
            {
                int[] ids = Kerzen.PublishedIds();
                if (!SameIds(ids, _lastIds))
                {
                    foreach (int id in ids) if (Array.IndexOf(_lastIds, id) < 0) Pending.Add(id);
                    Pending.RemoveWhere(p => Array.IndexOf(ids, p) < 0);
                    _lastIds = ids;
                }
                if (Pending.Count > 0 && GameMap.instance != null && TilemapManager.instance != null)
                {
                    var done = new List<int>();
                    foreach (int id in Pending) if (Visit(id, repaint: true, out _, out _)) done.Add(id);
                    foreach (int id in done) Pending.Remove(id);
                }
                if (Time.realtimeSinceStartup >= _nextCheck)
                {
                    _nextCheck = Time.realtimeSinceStartup + 1f;
                    ArtState.Clear();
                    var sb = new System.Text.StringBuilder();
                    foreach (int id in ids)
                    {
                        if (!Visit(id, repaint: false, out int tiles, out int ours)) continue;
                        ArtState[id] = (tiles, ours);
                        sb.Append(id).Append(':').Append(ours).Append('/').Append(tiles).Append(' ');
                    }
                    _artStatus = sb.ToString().Trim();
                }
            }
            catch (Exception e)
            {
                ArtRegistered = false;   // Nachmalen abschalten, Kachelpaket bleibt
                Plugin.Log.LogError("Kerzenzieher-Grafik: Nachmalen abgeschaltet (Ausnahme): " + e);
            }
        }

        private static bool SameIds(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // Alle Kacheln des Gebäudes (Fenster um die linke obere Kachel, Gebäude-ID der Kachel muss passen).
        // repaint: Vanilla-Bilder ersetzen; Rückgabe false, wenn das Gebäude/Karte (noch) nicht lesbar ist.
        private static bool Visit(int id, bool repaint, out int tiles, out int ours)
        {
            tiles = ours = 0;
            GameMap map = GameMap.instance;
            if (map == null || !Kerzen.IsCandleMaker(id) || !Kerzen.TryOrigin(id, out int ox, out int oy)) return false;
            GameTileManagerAPI t = GameTileManagerAPI.Instance;
            int[,] heights = repaint && PixelHeights != null ? PixelHeights(map) : null;
            for (int y = oy - 4; y <= oy + 5; y++)
                for (int x = ox - 4; x <= ox + 5; x++)
                {
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    int tid = t.GetTileId(x, y);
                    if (!t.IsValidTileId(tid) || t.GetTileBuildingId(tid) != id) continue;
                    map.mapGameTileToTilemapCoord(x, y, out int mx, out int my);
                    GameMapTile tile = map.getMapTile(mx, my);
                    if (tile == null || tile.tileImage == null) continue;
                    tiles++;
                    string name = tile.tileImage.name ?? "";
                    if (name.StartsWith("BienenstockDE ", StringComparison.Ordinal)) { ours++; continue; }
                    if (!repaint || !TryImage(name, out int image) || !_sprites.TryGetValue((GmDatei, image), out Sprite sprite)) continue;
                    tile.tileImage = sprite;
                    if (heights != null && tile.row >= 0 && tile.row < heights.GetLength(0) && tile.column >= 0 && tile.column < heights.GetLength(1))
                        heights[tile.row, tile.column] = (int)(tile.height * 32f + (sprite.rect.height - 32f) / 2f);
                    TilemapManager.instance.triggerTMTileRefresh(new Vector2Int(mx, my), tile.row, tile.column, false);
                    ours++;
                    Interlocked.Increment(ref Repainted);
                }
            return tiles > 0;
        }

        // Vanilla-Spritename "tile_workshops 1008" → 1008 (nur Brauerei-Bereich).
        private static bool TryImage(string name, out int image)
        {
            image = 0;
            if (!name.StartsWith(Gruppe + " ", StringComparison.Ordinal)) return false;
            string rest = name.Substring(Gruppe.Length + 1).Trim().TrimEnd('x');
            return int.TryParse(rest, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out image) &&
                   image >= ErstesBild && image < ErstesBild + Anzahl;
        }

        /// <summary>Malzustand eines Kerzenziehers bei der letzten Prüfung (Unity, je Sekunde): Kacheln / davon unser Bild.</summary>
        internal static bool TryArtState(int id, out int tiles, out int ours)
        {
            tiles = ours = -1;
            if (!ArtState.TryGetValue(id, out var s)) return false;
            tiles = s.Tiles; ours = s.Ours;
            return true;
        }

        internal static string ArtStatus => _artStatus;

        // Paint (Unity-Thread): nur Wertvergleiche + ein Lesen der veröffentlichten Tabelle.
        private static bool IstKerzenzieher(WorldTileInfo tile) =>
            tile.BuildingType == Kerzen.BaseType && Kerzen.IsCandleMaker(tile.BuildingId);

        private static bool _failed;

        private static void OnTile(ref TileGraphicPaint paint)
        {
            if (_failed || !KerzenUi.PlacementMode || paint.Pass != TileGraphicPass.VisibleTile || paint.IsClaimed) return;
            if (paint.File != GmDatei || paint.Image < ErstesBild || paint.Image >= ErstesBild + Anzahl) return;
            GameMapTile tile = paint.Tile;
            if (ReferenceEquals(tile, null)) return;
            try
            {
                if (!_sprites.TryGetValue((GmDatei, paint.Image), out Sprite sprite)) return;
                GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
                if (!tiles.IsTileInsideMapBounds(tile.gameMapX, tile.gameMapY)) return;
                int id = tiles.GetTileId(tile.gameMapX, tile.gameMapY);
                if (!tiles.IsValidTileId(id) || tiles.GetTileBuildingId(id) != 0) return;   // echte Gebäude: nie
                if (!paint.TryClaim()) return;
                tile.tileImage = sprite;
                Interlocked.Increment(ref PreviewPaints);
            }
            catch (Exception e)
            {
                _failed = true;
                Plugin.Log.LogError("Kerzenzieher-Vorschau abgeschaltet (Ausnahme im Paint): " + e);
            }
        }
    }
}
