// Blumen-Boden um Bienenstöcke (0.15.0), Entscheidung xCara 04.12.2026: nur Optik, keine Bausperre; weg bei Abriss/Zerstörung.
// Recherche <doc> §2.
//
// Nur Darstellung, lokal je Rechner, nichts gespeichert, nicht synchronisiert.
// - Honig.Scan veröffentlicht je Spielsekunde die Ecken der fertigen Bienenstöcke (Honig.HiveOrigins).
// - Poll (PresentationEvents.GuiChecks, einmal je Sekunde): jede freie Bodenkachel (ohne Gebäude) im Radius (Beete.Radius, also
//   genau der Bereich, in dem Beete zählen) bekommt eine Blumen-Variante ihres aktuellen Bodenbilds. Dichte nach Abstand zum
//   Bienenstock: 0–2 dicht, 3–5 mittel, sonst locker. Fällt eine Kachel aus allen Radien (Abriss), bekommt sie ihr gemerktes
//   Originalbild zurück.
// - Blumen-Varianten werden zur Laufzeit aus dem Originalbild erzeugt (GPU-Kopie per Blit, Blüten in 5 Farben nur auf deckende
//   Pixel) und je (Bild, Dichte, Variante) zwischengespeichert. Damit passt jede Bodenart (Gras, Makro-Gras, Sand …).
// - Malt das Spiel eine Kachel neu (Drehen, Laden, Bauen), setzt der nächste Poll die Blumen wieder.
using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Presentation;
using SHCDESE.API;
using UnityEngine;
using xCara.Core;

namespace xCara.HoneyAndCandles
{
    internal static class BlumenBoden
    {
        internal static bool An = true;
        internal static int Radius = 8;
        private const string Prefix = "BienenstockDE Blumen ";

        // Bodengruppen, die Blumen bekommen (Spritenamen "gruppe bild").
        private static readonly string[] Gruppen = { "tile_land8 ", "tile_land_macros ", "tile_land_and_stones " };

        private static readonly Dictionary<(string, int, int), Sprite> Cache = new Dictionary<(string, int, int), Sprite>();
        private static readonly Dictionary<(int, int), Sprite> Originale = new Dictionary<(int, int), Sprite>();
        private static Dictionary<(int, int), int> _aktiv = new Dictionary<(int, int), int>();
        private static float _next;

        internal static long Painted, Restored, Generated, Dots, OpaqueSum;
        /// <summary>Diagnose: erstes erzeugtes Bild (Kopie vor und nach den Blüten), für die Abnahme.</summary>
        internal static Texture2D DebugBefore, DebugAfter;
        internal static string DebugInfo = "";
        internal static volatile string Status = "";

        internal static void PollRegistrieren()
        {
            if (!An) { Plugin.Log.LogInfo("Blumen-Boden aus (Beete.BlumenBoden = false)."); return; }
            if (PresentationEvents.TryRegister(PresentationOperation.GuiChecks, Plugin.Guid, "beehive-flowers", null, _ => Poll(), out string reason))
                Plugin.Log.LogInfo($"Blumen-Boden: Radius {Radius} um fertige Bienenstöcke, Nachmalen an die GUI-Prüfungen gehängt.");
            else Plugin.Log.LogWarning("Blumen-Boden NICHT angemeldet: " + reason);
        }

        private static void Poll()
        {
            if (!An || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 1f;
            try
            {
                GameMap map = GameMap.instance;
                if (map == null || TilemapManager.instance == null) return;
                int[] origins = Honig.HiveOrigins;
                if (origins == null) { if (_aktiv.Count > 0) Aufraeumen(map, new Dictionary<(int, int), int>()); return; }
                var soll = new Dictionary<(int, int), int>();
                GameTileManagerAPI t = GameTileManagerAPI.Instance;
                int size = Math.Max(1, Honig.HiveSize);
                foreach (int o in origins)
                {
                    int hx = o & 0xFFFF, hy = o >> 16;
                    for (int y = hy - Radius; y < hy + size + Radius; y++)
                        for (int x = hx - Radius; x < hx + size + Radius; x++)
                        {
                            int dx = Math.Max(0, Math.Max(x - (hx + size - 1), hx - x));
                            int dy = Math.Max(0, Math.Max(y - (hy + size - 1), hy - y));
                            int d = Math.Max(dx, dy);
                            if (d == 0) continue;
                            int dichte = d <= 2 ? 3 : d <= 5 ? 2 : 1;
                            if (!soll.TryGetValue((x, y), out int alt) || alt < dichte) soll[(x, y)] = dichte;
                        }
                }
                int gemalt = 0;
                foreach (var kv in soll)
                {
                    int x = kv.Key.Item1, y = kv.Key.Item2;
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    int tid = t.GetTileId(x, y);
                    if (!t.IsValidTileId(tid) || t.GetTileBuildingId(tid) != 0) continue;
                    map.mapGameTileToTilemapCoord(x, y, out int mx, out int my);
                    GameMapTile tile = map.getMapTile(mx, my);
                    if (tile?.tileImage == null) continue;
                    string name = tile.tileImage.name ?? "";
                    bool unsere = name.StartsWith(Prefix, StringComparison.Ordinal);
                    if (unsere && _aktiv.TryGetValue(kv.Key, out int jetzt) && jetzt == kv.Value) continue;
                    Sprite orig = unsere ? (Originale.TryGetValue(kv.Key, out Sprite o2) ? o2 : null) : tile.tileImage;
                    if (orig == null || !IstBoden(orig.name)) continue;
                    Sprite blumen = Variante(orig, kv.Value, (x * 7 + y * 13) & 3);
                    if (blumen == null) continue;
                    Originale[kv.Key] = orig;
                    tile.tileImage = blumen;
                    TilemapManager.instance.triggerTMTileRefresh(new Vector2Int(mx, my), tile.row, tile.column, false);
                    gemalt++;
                }
                Painted += gemalt;
                var neu = new Dictionary<(int, int), int>(soll);
                Aufraeumen(map, neu);
                Status = $"hives={origins.Length} tiles={soll.Count} painted+={gemalt} cache={Cache.Count} restored={Restored}";
            }
            catch (Exception e)
            {
                An = false;
                Plugin.Log.LogError("Blumen-Boden abgeschaltet (Ausnahme): " + e);
            }
        }

        // Kacheln, die nicht mehr im Soll sind, zurück auf ihr Original (nur wenn dort noch unser Bild liegt).
        private static void Aufraeumen(GameMap map, Dictionary<(int, int), int> soll)
        {
            GameTileManagerAPI t = GameTileManagerAPI.Instance;
            var weg = new List<(int, int)>();
            foreach (var kv in Originale)
                if (!soll.ContainsKey(kv.Key)) weg.Add(kv.Key);
            foreach (var key in weg)
            {
                Sprite orig = Originale[key];
                Originale.Remove(key);
                if (!t.IsTileInsideMapBounds(key.Item1, key.Item2)) continue;
                map.mapGameTileToTilemapCoord(key.Item1, key.Item2, out int mx, out int my);
                GameMapTile tile = map.getMapTile(mx, my);
                if (tile?.tileImage == null || !(tile.tileImage.name ?? "").StartsWith(Prefix, StringComparison.Ordinal)) continue;
                tile.tileImage = orig;
                TilemapManager.instance.triggerTMTileRefresh(new Vector2Int(mx, my), tile.row, tile.column, false);
                Restored++;
            }
            _aktiv = soll;
        }

        private static bool IstBoden(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (string g in Gruppen) if (name.StartsWith(g, StringComparison.Ordinal)) return true;
            return false;
        }

        // ---- Bilderzeugung (Unity-Thread)

        private static readonly Color32[] Farben =
        {
            new Color32(250, 214, 60, 255), new Color32(250, 250, 240, 255), new Color32(225, 50, 60, 255),
            new Color32(170, 90, 215, 255), new Color32(245, 130, 185, 255),
        };

        private static Sprite Variante(Sprite orig, int dichte, int variante)
        {
            var key = (orig.name, dichte, variante);
            if (Cache.TryGetValue(key, out Sprite s)) return s;
            s = Erzeugen(orig, dichte, variante);
            Cache[key] = s;   // auch null merken: nicht jede Sekunde neu versuchen
            if (s != null) Generated++;
            return s;
        }

        private static Sprite Erzeugen(Sprite orig, int dichte, int variante)
        {
            Rect r = orig.textureRect;
            int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
            if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;
            Texture src = orig.texture;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture vorher = RenderTexture.active;
            Texture2D tex;
            try
            {
                var scale = new Vector2(r.width / src.width, r.height / src.height);
                var offset = new Vector2(r.x / src.width, r.y / src.height);
                Graphics.Blit(src, rt, scale, offset);
                RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            }
            finally
            {
                RenderTexture.active = vorher;
                RenderTexture.ReleaseTemporary(rt);
            }
            Color32[] px = tex.GetPixels32();
            int opaque = 0;
            foreach (Color32 c in px) if (c.a >= 200) opaque++;
            OpaqueSum += opaque;
            if (DebugBefore == null) { DebugBefore = new Texture2D(w, h, TextureFormat.RGBA32, false); DebugBefore.SetPixels32(px); DebugBefore.Apply(); }
            // Blüten: vier Blütenblätter (Kreuz) mit Mitte und Stielpixel, nur auf deckendem Boden (3×3 deckend).
            int bluten = (dichte == 3 ? 30 : dichte == 2 ? 18 : 9) * w * h / (64 * 41);
            var rnd = new System.Random(orig.name.GetHashCode() ^ (dichte * 7919) ^ (variante * 104729));
            for (int i = 0, versuche = 0; i < bluten && versuche < bluten * 10; versuche++)
            {
                int x = rnd.Next(2, w - 2), y = rnd.Next(2, h - 2);
                if (!Deckend(px, w, h, x, y) || !Gruen(px[y * w + x])) continue;
                int f = rnd.Next(Farben.Length);
                Color32 c = Farben[f];
                // Unity: y = 0 unten → Stiel liegt unter der Blüte bei y − 2.
                Setzen(px, w, h, x, y + 1, c); Setzen(px, w, h, x - 1, y, c); Setzen(px, w, h, x + 1, y, c); Setzen(px, w, h, x, y - 1, c);
                Setzen(px, w, h, x, y, f == 0 ? new Color32(150, 90, 20, 255) : new Color32(255, 220, 80, 255));
                Setzen(px, w, h, x, y - 2, new Color32(40, 90, 30, 255));
                Dots++;
                i++;
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            if (DebugAfter == null)
            {
                DebugAfter = tex;
                DebugInfo = $"{orig.name} rect={r} tex={src.width}x{src.height} {src.GetType().Name} opaque={opaque}/{w * h} ppu={orig.pixelsPerUnit} pivot={orig.pivot}";
            }
            Vector2 pivot = new Vector2(orig.pivot.x / r.width, orig.pivot.y / r.height);
            Sprite s = Sprite.Create(tex, new Rect(0, 0, w, h), pivot, orig.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            s.name = Prefix + orig.name + " d" + dichte + " v" + variante;
            return s;
        }

        // Nur auf Gras: Grünanteil vorn (keine Blumen auf Erde, Sand, Fels).
        private static bool Gruen(Color32 c) => c.g > c.r + 6 && c.g > c.b + 20;

        private static bool Deckend(Color32[] px, int w, int h, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if (xx < 0 || yy < 0 || xx >= w || yy >= h || px[yy * w + xx].a < 200) return false;
                }
            return true;
        }

        private static void Setzen(Color32[] px, int w, int h, int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || px[y * w + x].a < 200) return;
            px[y * w + x] = c;
        }

    }
}
