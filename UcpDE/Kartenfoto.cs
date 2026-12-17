// o_map_screenshot – Strg+F11 speichert die ganze Karte als ein PNG (ohne Oberfläche, Mauszeiger und Wetter).
// Idee wie das UCP-Modul „map-screenshot“ (Krarilotus), nur nach dessen Beschreibung; eigene Umsetzung für DE (reines C#).
// Ablauf über zwei Bilder, das Spiel steht so lange (Director.SafeToSave, wie beim Speichern):
//   Bild 1: Die Engine liefert Kacheln und Figuren nur für den Kameraausschnitt (GameMap.cachedRenderBounds… → DLL_RunTick).
//           Einmal die Grenzen auf die ganze Karte setzen und EINEN Engine-Durchlauf im Pausenmodus anfordern (DLL_RunTick mit
//           paused=1 überspringt die Simulation bei 0x8699A), Puffer wie Director.Update verarbeiten, alle Kacheln auffrischen.
//   Bild 2: alle Kartenzeilen einschalten, eine eigene Kamera kachelweise in eine RenderTexture rendern (synchron), danach die Zeilen
//           wieder nach der Spielkamera filtern. Die Spielkamera wird nie bewegt – Ausschnitt und Zoom bleiben.
// Speicher: je Streifen (512 Bildzeilen) ein Puffer, höchstens 4 gleichzeitig; ein Hintergrund-Thread schreibt das PNG fortlaufend.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;

namespace UcpDE
{
    internal static class Kartenfoto
    {
        // Auskunft für Abnahmetests
        internal static string LetzteDatei, Fehler;
        internal static int Fertig, Breite, Hoehe, RenderMs;

        private const int StreifenHoehe = 512, KachelBreite = 1024, PixelJeFeld = 64;
        private static ConfigEntry<KeyCode> _taste;
        private static ConfigEntry<string> _ordner;
        private static ConfigEntry<float> _massstab;
        private static ConfigEntry<int> _maxMp;
        private static bool _an, _angehalten;
        private static int _phase;          // 0 = nichts, 1 = Karte holen, 2 = rendern
        private static int _versuche;
        private static volatile bool _schreibt;

        internal static void Starten(ConfigFile cfg)
        {
            _taste = cfg.Bind("MapScreenshot", "Key", KeyCode.F11, "Key for the photo of the whole map, together with Ctrl.");
            _ordner = cfg.Bind("MapScreenshot", "Folder", "", "Target folder; empty = Pictures/SHC_DE.");
            _massstab = cfg.Bind("MapScreenshot", "Scale", 0.5f, new ConfigDescription("Size of the image: 1 = as in the game at zoom 100 % (64 pixels per tile), 0.5 = half as wide and high (map 400: about 6300 x 3150 pixels).", new AcceptableValueRange<float>(0.1f, 1f)));
            _maxMp = cfg.Bind("MapScreenshot", "MaxMegapixels", 100, new ConfigDescription("Upper limit in million pixels; larger images are scaled down.", new AcceptableValueRange<int>(2, 400)));
            new Harmony("xcara.ucpde.kartenfoto").Patch(AccessTools.Method(typeof(MainControls), "Update"), postfix: new HarmonyMethod(typeof(Kartenfoto), nameof(Update)));
            _an = true;
            Plugin.Log.LogInfo("[o_map_screenshot] active: Ctrl+" + _taste.Value + ".");
        }

        // löst ein Foto aus (Taste oder Abnahmetest); false = gerade nicht möglich
        internal static bool Ausloesen()
        {
            if (!_an || _phase != 0 || _schreibt || !Moeglich()) return false;
            Fehler = null;
            _versuche = 0;
            _phase = 1;
            return true;
        }

        private static bool Moeglich() =>
            Director.instance != null && Director.instance.SimRunning && !Director.instance.MultiplayerGame &&
            FatControler.currentScene == Enums.SceneIDS.ActualMainGame && GameMap.instance != null && TilemapManager.instance != null &&
            ObjectPool.instance != null && Camera.main != null;

        // jedes Bild (Postfix auf MainControls.Update)
        private static void Update()
        {
            if (!_an) return;
            try
            {
                if (_phase == 0)
                {
                    if (Input.GetKeyDown(_taste.Value) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && !Ausloesen())
                        Plugin.Log.LogInfo("[o_map_screenshot] not possible right now (multiplayer, menu, or the last image is still being written).");
                    return;
                }
                if (!Moeglich()) throw new InvalidOperationException("Game was left");
                if (_phase == 1) { if (KarteHolen()) _phase = 2; }
                else { Rendern(); Ende(); }
            }
            catch (Exception e)
            {
                Fehler = e.Message;
                Plugin.Log.LogError("[o_map_screenshot] " + e);
                Ende();
            }
        }

        private static void Ende()
        {
            _phase = 0;
            if (!_angehalten) return;
            _angehalten = false;
            try { Director.instance.FinishedSaving(); } catch (Exception e) { Plugin.Log.LogError("[o_map_screenshot] " + e); }
        }

        // ---------------------------------------------------------------- Bild 1: ganze Karte von der Engine holen
        private static readonly FieldInfo FFrames = AccessTools.Field(typeof(Director), "FramesToProcess");
        private static readonly FieldInfo FInEngine = AccessTools.Field(typeof(Director), "InEngine");
        private static readonly FieldInfo FStufe = AccessTools.Field(typeof(Director), "lowFPSCompensationLevel");
        private static readonly FieldInfo FZoomStufe = AccessTools.Field(typeof(GameMap), "screenZoom");

        private static bool Beschaeftigt(Director d) => (int)FFrames.GetValue(d) > 0 || (bool)FInEngine.GetValue(d);

        private static bool KarteHolen()
        {
            var d = Director.instance; var g = GameMap.instance;
            if (!d.SafeToSave(true))
            {
                if (++_versuche >= 5) throw new InvalidOperationException("Engine could not be stopped");
                return false;
            }
            _angehalten = true;
            PufferVerarbeiten(g);
            int l = g.cachedRenderBoundsLeft, r = g.cachedRenderBoundsRight, o = g.cachedRenderBoundsTop, u = g.cachedRenderBoundsBottom;
            object zoomStufe = FZoomStufe.GetValue(g);
            try
            {
                g.cachedRenderBoundsLeft = 1; g.cachedRenderBoundsTop = 1;
                g.cachedRenderBoundsRight = GameMap.tilemapSize; g.cachedRenderBoundsBottom = GameMap.tilemapSize;
                FZoomStufe.SetValue(g, 1);              // volle Einzelheiten auch bei weit herausgezoomter Kamera
                // bei gedrosselter Bildausgabe zählt nur jeder n-te Durchlauf
                FFrames.SetValue(d, Math.Max(1, (int)FStufe.GetValue(d)));
                for (int i = 0; i < 400 && Beschaeftigt(d); i++) Thread.Sleep(5);
                if (Beschaeftigt(d)) throw new InvalidOperationException("Engine does not deliver the map");
            }
            finally
            {
                g.cachedRenderBoundsLeft = l; g.cachedRenderBoundsRight = r; g.cachedRenderBoundsTop = o; g.cachedRenderBoundsBottom = u;
                FZoomStufe.SetValue(g, zoomStufe);
            }
            int eintraege = PufferVerarbeiten(g);
            AllesZeigen();
            TilemapManager.instance.endTileRefresh(true);
            g.experimentalRowManager();                 // bis zum Rendern wieder nur der Ausschnitt
            Plugin.Log.LogInfo("[o_map_screenshot] Map " + GameMap.tilemapSize + ": " + eintraege + " entries from the engine.");
            return true;
        }

        private static int PufferVerarbeiten(GameMap g)
        {
            int n = 0;
            for (int i = 0; i < 12; i++)
            {
                var p = MemoryBuffers.instance.getNextBufferToRender();
                if (p == null) break;
                n += Math.Max(0, p.numTiles);
                try { g.processTestMap(p.memory, p.numTiles, p.gameState, p.radarMap); }
                finally { MemoryBuffers.instance.returnBuffer(p); }
            }
            return n;
        }

        private static void AllesZeigen()
        {
            int n = GameMap.tilemapSize;
            TilemapManager.instance.filterRows(1, n, 0, n, null);
            ObjectPool.instance.filterRows(1, n, 0, n);
        }

        // ---------------------------------------------------------------- Bild 2: rendern
        private static void Rendern()
        {
            var uhr = System.Diagnostics.Stopwatch.StartNew();
            int n = GameMap.tilemapSize;
            // Kartenfläche in Welteinheiten wie die Kameragrenzen des Spiels (CameraControls2D.boundsFixCamera), ohne schwarzen Rand
            float links = -n / 4f + 1f, rechts = n / 4f - 1f, unten = n / 8f + 1f, oben = n * 3f / 8f - 0.5f;
            float s = Mathf.Clamp(_massstab.Value, 0.1f, 1f);
            double mp = (double)(rechts - links) * (oben - unten) * PixelJeFeld * PixelJeFeld * s * s / 1e6;
            if (mp > _maxMp.Value) s *= (float)Math.Sqrt(_maxMp.Value / mp);
            float ppu = PixelJeFeld * s;
            int breite = (int)((rechts - links) * ppu), hoehe = (int)((oben - unten) * ppu);
            int ss = s < 0.999f ? 2 : 1;                // verkleinert: doppelt so groß rendern und glätten

            string ordner = string.IsNullOrWhiteSpace(_ordner.Value) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SHC_DE") : _ordner.Value;
            Directory.CreateDirectory(ordner);
            string stamm = Path.Combine(ordner, "karte_" + DateTime.Now.ToString("yyMMdd_HHmmss")), datei = stamm + ".png";
            for (int i = 2; File.Exists(datei); i++) datei = stamm + "_" + i + ".png";

            var kette = new BlockingCollection<byte[]>(2);
            var frei = new ConcurrentBag<byte[]>();
            Exception schreibfehler = null;
            bool vollstaendig = false;
            int zeile = 1 + breite * 3;
            _schreibt = true;
            new Thread(() =>
            {
                string teil = datei + ".teil";
                try
                {
                    using (var png = new PngSchreiber(teil, breite, hoehe))
                    {
                        int rest = hoehe;
                        foreach (var b in kette.GetConsumingEnumerable())
                        {
                            int h = Math.Min(StreifenHoehe, rest);
                            png.Zeilen(b, h, zeile);
                            rest -= h;
                            frei.Add(b);
                        }
                        if (rest != 0 || !Volatile.Read(ref vollstaendig)) throw new InvalidOperationException("Image incomplete");
                        png.Abschliessen();
                    }
                    File.Move(teil, datei);
                    Breite = breite; Hoehe = hoehe; LetzteDatei = datei;
                    Plugin.Log.LogInfo("[o_map_screenshot] saved: " + datei + " (" + breite + " x " + hoehe + ", " + new FileInfo(datei).Length / 1048576 + " MB).");
                    Interlocked.Increment(ref Fertig);
                }
                catch (Exception e)
                {
                    schreibfehler = e;
                    if (Fehler == null) Fehler = e.Message;
                    Plugin.Log.LogError("[o_map_screenshot] " + e);
                    try { if (File.Exists(teil)) File.Delete(teil); } catch { }
                }
                finally { _schreibt = false; }
            }) { IsBackground = true, Name = "UcpDE Kartenfoto" }.Start();

            RenderTexture gross = null, klein = null, vorher = RenderTexture.active; Texture2D tex = null; GameObject kam = null;
            var versteckt = new List<Renderer>();
            bool wetter = Wetter.Verstecken(true);
            try
            {
                AllesZeigen();
                foreach (string f in new[] { "mouseCursorGO", "mouseCursorGO2" })
                    if (AccessTools.Field(typeof(GameMap), f)?.GetValue(GameMap.instance) is GameObject m && m != null && m.TryGetComponent<Renderer>(out var mr) && mr.enabled)
                    { mr.enabled = false; versteckt.Add(mr); }
                gross = new RenderTexture(KachelBreite * ss, StreifenHoehe * ss, 24, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Bilinear };
                gross.Create();
                if (ss > 1) { klein = new RenderTexture(KachelBreite, StreifenHoehe, 0, RenderTextureFormat.ARGB32); klein.Create(); }
                tex = new Texture2D(KachelBreite, StreifenHoehe, TextureFormat.RGB24, false);
                var cam = EigeneKamera(gross, out kam);
                cam.orthographicSize = StreifenHoehe / ppu * 0.5f;
                float z = Camera.main.transform.position.z;
                for (int y0 = 0; y0 < hoehe && schreibfehler == null; y0 += StreifenHoehe)
                {
                    int h = Math.Min(StreifenHoehe, hoehe - y0);
                    if (!frei.TryTake(out byte[] puffer)) puffer = new byte[StreifenHoehe * zeile];
                    for (int x0 = 0; x0 < breite; x0 += KachelBreite)
                    {
                        int w = Math.Min(KachelBreite, breite - x0);
                        cam.transform.position = new Vector3(links + (x0 + KachelBreite * 0.5f) / ppu, oben - (y0 + StreifenHoehe * 0.5f) / ppu, z);
                        cam.Render();
                        if (klein != null) Graphics.Blit(gross, klein);
                        RenderTexture.active = klein != null ? klein : gross;
                        tex.ReadPixels(new Rect(0, 0, KachelBreite, StreifenHoehe), 0, 0, false);
                        NativeArray<byte> roh = tex.GetRawTextureData<byte>();
                        for (int y = 0; y < h; y++)     // Texturzeilen laufen von unten nach oben
                            NativeArray<byte>.Copy(roh, (StreifenHoehe - 1 - y) * KachelBreite * 3, puffer, y * zeile + 1 + x0 * 3, w * 3);
                    }
                    while (schreibfehler == null && !kette.TryAdd(puffer, 200)) { }
                }
                Volatile.Write(ref vollstaendig, true);
            }
            finally
            {
                kette.CompleteAdding();
                RenderTexture.active = vorher;
                foreach (var m in versteckt) if (m != null) m.enabled = true;
                if (wetter) Wetter.Verstecken(false);
                if (kam != null) UnityEngine.Object.DestroyImmediate(kam);
                foreach (var t in new[] { gross, klein }) if (t != null) { t.Release(); UnityEngine.Object.Destroy(t); }
                if (tex != null) UnityEngine.Object.Destroy(tex);
                GameMap.instance.experimentalRowManager();
            }
            RenderMs = (int)uhr.ElapsedMilliseconds;
            Plugin.Log.LogInfo("[o_map_screenshot] " + breite + " x " + hoehe + " pixels rendered in " + RenderMs + " ms (scale " + s.ToString("0.00") + ").");
        }

        // Eigene Kamera mit den Einstellungen der Spielkamera. Die Oberfläche (NoesisView) hängt nur an der Spielkamera und fehlt hier.
        internal static Camera EigeneKamera(RenderTexture ziel, out GameObject go)
        {
            Camera haupt = Camera.main;
            go = new GameObject("UcpDE_Kamera");
            var c = go.AddComponent<Camera>();
            c.enabled = false;
            c.CopyFrom(haupt);
            c.enabled = false;
            c.rect = new Rect(0, 0, 1, 1);
            c.targetTexture = ziel;
            c.aspect = (float)ziel.width / ziel.height;
            // URP-Zusatzdaten (Renderer-Nummer u. a.) übernehmen
            Component zusatz = haupt.GetComponent("UniversalAdditionalCameraData");
            if (zusatz != null)
            {
                Type t = zusatz.GetType();
                Component neu = go.GetComponent(t);
                if (neu == null) neu = go.AddComponent(t);
                foreach (string f in new[] { "m_RendererIndex", "m_RenderPostProcessing", "m_Antialiasing", "m_AntialiasingQuality", "m_VolumeLayerMask", "m_RenderShadows" })
                {
                    var fi = AccessTools.Field(t, f);
                    if (fi != null) fi.SetValue(neu, fi.GetValue(zusatz));
                }
            }
            return c;
        }

        // ---------------------------------------------------------------- PNG fortlaufend schreiben (RGB, 8 Bit, Filter „Sub“)
        private sealed class PngSchreiber : IDisposable
        {
            private readonly FileStream _f;
            private readonly MemoryStream _daten = new MemoryStream();
            private DeflateStream _deflate;
            private uint _a = 1, _b;
            private static readonly uint[] Tab = Tabelle();

            private static uint[] Tabelle()
            {
                var t = new uint[256];
                for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[i] = c; }
                return t;
            }

            internal PngSchreiber(string datei, int w, int h)
            {
                _f = new FileStream(datei, FileMode.Create, FileAccess.Write);
                _f.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
                var k = new byte[13];
                Gross(k, 0, (uint)w); Gross(k, 4, (uint)h); k[8] = 8; k[9] = 2;
                Block("IHDR", k, 13);
                _daten.WriteByte(0x78); _daten.WriteByte(0x01);
                _deflate = new DeflateStream(_daten, System.IO.Compression.CompressionLevel.Fastest, true);
            }

            private static void Gross(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

            private void Block(string typ, byte[] d, int n)
            {
                var k = new byte[8];
                Gross(k, 0, (uint)n);
                for (int i = 0; i < 4; i++) k[4 + i] = (byte)typ[i];
                uint c = 0xFFFFFFFF;
                for (int i = 4; i < 8; i++) c = Tab[(c ^ k[i]) & 0xFF] ^ (c >> 8);
                for (int i = 0; i < n; i++) c = Tab[(c ^ d[i]) & 0xFF] ^ (c >> 8);
                _f.Write(k, 0, 8);
                _f.Write(d, 0, n);
                var e = new byte[4]; Gross(e, 0, ~c);
                _f.Write(e, 0, 4);
            }

            internal void Zeilen(byte[] b, int anzahl, int zeile)
            {
                for (int y = 0; y < anzahl; y++)
                {
                    int o = y * zeile;
                    b[o] = 1;
                    for (int i = o + zeile - 1; i >= o + 4; i--) b[i] -= b[i - 3];
                }
                int len = anzahl * zeile;
                uint a = _a, s = _b;
                for (int i = 0; i < len;)
                {
                    int bis = Math.Min(len, i + 5552);
                    for (; i < bis; i++) { a += b[i]; s += a; }
                    a %= 65521; s %= 65521;
                }
                _a = a; _b = s;
                _deflate.Write(b, 0, len);
                if (_daten.Length > 1 << 20) Ausgeben();
            }

            private void Ausgeben()
            {
                if (_daten.Length == 0) return;
                Block("IDAT", _daten.GetBuffer(), (int)_daten.Length);
                _daten.SetLength(0);
            }

            internal void Abschliessen()
            {
                _deflate.Dispose(); _deflate = null;
                var p = new byte[4]; Gross(p, 0, (_b << 16) | _a);
                _daten.Write(p, 0, 4);
                Ausgeben();
                Block("IEND", new byte[0], 0);
            }

            public void Dispose() { try { _deflate?.Dispose(); } catch { } _f.Dispose(); }
        }
    }
}
