// o_weather – rein optisches Wetter (Regen, Schnee, Staub) über der Karte und unter der Oberfläche.
// Idee wie das UCP-Modul „map-weather“ (Krarilotus), nur nach dessen Beschreibung; eigene Umsetzung für DE (reines C#).
// Ein einziges Mesh mit höchstens 1400 Vierecken in Weltkoordinaten, gezeichnet mit dem Sprite-Shader des Spiels vor allen
// Kartengrafiken (Sortierung 32000). Die Teilchen hängen an der Karte (Scrollen nimmt sie nicht mit) und werden am Rand des
// Kameraausschnitts auf die andere Seite gesetzt. Kein Collider – Klicks gehen durch; die Oberfläche (Noesis) liegt darüber.
// Nur Anzeige: keine Spielwerte, kein Zufall der Engine. Im Karteneditor aus.
using System;
using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using UnityEngine;

namespace UcpDE
{
    internal static class Wetter
    {
        internal static string Erzwungen;           // Abnahmetest: Art vorgeben (null = Einstellung)
        internal static string Aktuell = "aus";
        private static string Intern(string w) => w == "off" ? "aus" : w == "rain" ? "regen" : w == "snow" ? "schnee" : w == "dust" ? "staub" : "wechselnd";
        internal static float Blende;
        internal static string Fehler;

        private const int Max = 1400;
        private static readonly string[] Arten = { "regen", "schnee", "staub" };
        private static ConfigEntry<string> _art;
        private static ConfigEntry<int> _staerke, _dauer, _pause;
        private static bool _an;
        private static GameObject _go;
        private static Mesh _mesh;
        private static MeshRenderer _bild;
        private static Material _material;
        private static Texture2D _textur;
        private static readonly Vector3[] _ecken = new Vector3[Max * 4];
        private static readonly Color32[] _farben = new Color32[Max * 4];
        private static readonly float[] _x = new float[Max], _y = new float[Max], _f = new float[Max], _ph = new float[Max];
        private static readonly System.Random _zufall = new System.Random();
        private static float _zeit, _uhr;
        private static bool _ruhe;
        private static string _los;
        private static int _zuletzt;

        internal static void Starten(ConfigFile cfg)
        {
            _art = cfg.Bind("Weather", "Type", "changing", new ConfigDescription("Weather over the map (display only): off, rain, snow, dust or changing.", new AcceptableValueList<string>("off", "rain", "snow", "dust", "changing")));
            _staerke = cfg.Bind("Weather", "Strength", 50, new ConfigDescription("Intensity (amount of particles) from 1 to 100.", new AcceptableValueRange<int>(1, 100)));
            _dauer = cfg.Bind("Weather", "Duration", 180, new ConfigDescription("Number of seconds (at game speed 40) a weather lasts, then the pause follows. 0 = permanent (for wechselnd: 180).", new AcceptableValueRange<int>(0, 36000)));
            _pause = cfg.Bind("Weather", "Pause", 120, new ConfigDescription("Seconds of clear weather between two weathers. 0 = no pause.", new AcceptableValueRange<int>(0, 36000)));
            for (int i = 0; i < Max; i++)
            {
                _x[i] = (float)_zufall.NextDouble() * 400f; _y[i] = (float)_zufall.NextDouble() * 400f;
                _f[i] = 0.7f + 0.6f * (float)_zufall.NextDouble(); _ph[i] = (float)_zufall.NextDouble() * 6.28f;
            }
            new Harmony("xcara.ucpde.wetter").Patch(AccessTools.Method(typeof(MainControls), "Update"), postfix: new HarmonyMethod(typeof(Wetter), nameof(Sicherstellen)));
            _an = true;
            Plugin.Log.LogInfo("[o_weather] active: " + _art.Value + ", intensity " + _staerke.Value + ".");
        }

        private sealed class Takt : MonoBehaviour
        {
            // nach der Kamerabewegung des Bildes (CameraControls2D.Update)
            private void LateUpdate() => Bild();
        }

        // Postfix auf MainControls.Update (Unity-Thread): Objekt anlegen, sobald ein Spiel läuft
        private static void Sicherstellen()
        {
            if (!_an || _go != null || !Moeglich()) return;
            try
            {
                var grund = spriteLoader.instance != null ? spriteLoader.instance.plainMaterials[0] : null;
                Shader sh = grund != null ? grund.shader : Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
                if (sh == null) throw new InvalidOperationException("sprite shader missing");
                if (_textur == null)
                {
                    const int N = 32;           // weicher runder Fleck, für alle Arten
                    _textur = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                    var p = new Color32[N * N];
                    for (int y = 0; y < N; y++)
                        for (int x = 0; x < N; x++)
                        {
                            float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f, r = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                            p[y * N + x] = new Color32(255, 255, 255, (byte)(255f * r * r * (3f - 2f * r)));
                        }
                    _textur.SetPixels32(p);
                    _textur.Apply(false, false);
                }
                if (_material == null) _material = new Material(sh) { mainTexture = _textur, hideFlags = HideFlags.HideAndDontSave };
                if (_mesh == null)
                {
                    _mesh = new Mesh { name = "UcpDE_Wetter", hideFlags = HideFlags.HideAndDontSave };
                    _mesh.MarkDynamic();
                    var idx = new int[Max * 6];
                    var uv = new Vector2[Max * 4];
                    for (int i = 0; i < Max; i++)
                    {
                        idx[i * 6] = i * 4; idx[i * 6 + 1] = i * 4 + 1; idx[i * 6 + 2] = i * 4 + 2;
                        idx[i * 6 + 3] = i * 4; idx[i * 6 + 4] = i * 4 + 2; idx[i * 6 + 5] = i * 4 + 3;
                        uv[i * 4] = new Vector2(0, 0); uv[i * 4 + 1] = new Vector2(0, 1); uv[i * 4 + 2] = new Vector2(1, 1); uv[i * 4 + 3] = new Vector2(1, 0);
                    }
                    _mesh.vertices = _ecken; _mesh.uv = uv; _mesh.colors32 = _farben; _mesh.triangles = idx;
                }
                _go = new GameObject("UcpDE_Wetter") { hideFlags = HideFlags.HideAndDontSave };
                int maske = Camera.main.cullingMask, ebene = 0;
                while (ebene < 31 && (maske & (1 << ebene)) == 0) ebene++;      // erste Ebene, die die Spielkamera zeigt
                _go.layer = ebene;
                UnityEngine.Object.DontDestroyOnLoad(_go);
                _go.AddComponent<MeshFilter>().sharedMesh = _mesh;
                _bild = _go.AddComponent<MeshRenderer>();
                _bild.sharedMaterial = _material;
                _bild.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _bild.receiveShadows = false;
                var ebenen = SortingLayer.layers;
                if (ebenen.Length > 0) _bild.sortingLayerID = ebenen[ebenen.Length - 1].id;
                _bild.sortingOrder = 32000;
                _bild.enabled = false;
                _go.AddComponent<Takt>();
            }
            catch (Exception e) { _an = false; Fehler = e.Message; Plugin.Log.LogError("[o_weather] " + e); }
        }

        private static bool Moeglich() =>
            Director.instance != null && Director.instance.SimRunning && FatControler.currentScene == Enums.SceneIDS.ActualMainGame &&
            PerfectPixelWithZoom.instance != null &&
            MainViewModel.Instance != null && !MainViewModel.Instance.IsMapEditorMode && Camera.main != null;

        // Kartenfoto: Wetter kurz ausblenden. Rückgabe: war sichtbar
        internal static bool Verstecken(bool weg)
        {
            if (_bild == null) return false;
            bool war = _bild.enabled;
            _bild.enabled = !weg;
            return war;
        }

        private static string Wunsch(float dt)
        {
            if (Erzwungen != null) return Erzwungen;
            string art = Intern(_art.Value);
            if (art == "aus") return "aus";
            bool wechsel = art == "wechselnd";
            int dauer = _dauer.Value, pause = _pause.Value;
            if (wechsel && dauer == 0) dauer = 180;
            if (dauer == 0) return art;
            _uhr += dt;
            if (_uhr >= (_ruhe ? pause : dauer))
            {
                _uhr = 0f;
                _ruhe = !_ruhe && pause > 0;
                if (!_ruhe) _los = null;
            }
            if (_ruhe) return "aus";
            if (!wechsel) return art;
            if (_los == null) { _zuletzt = (_zuletzt + 1 + _zufall.Next(Arten.Length - 1)) % Arten.Length; _los = Arten[_zuletzt]; }
            return _los;
        }

        private static void Bild()
        {
            if (!_an || _bild == null) return;
            try
            {
                if (!Moeglich()) { _bild.enabled = false; return; }
                float echt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                // Tempo folgt der Spielgeschwindigkeit (40 = normal); in der Pause steht das Wetter
                float dt = Director.instance.Paused ? 0f : echt * Mathf.Clamp(Director.instance.EngineFrameRate / 40f, 0.25f, 3f);
                _zeit += dt;
                string wunsch = Wunsch(dt);
                if (wunsch != Aktuell)
                {
                    Blende -= echt / 4f;        // in 4 s aus- bzw. einblenden
                    if (Blende <= 0f) { Blende = 0f; Aktuell = wunsch; }
                }
                else if (Aktuell != "aus") Blende = Mathf.Min(1f, Blende + echt / 4f);
                bool an = Aktuell != "aus" && Blende > 0f;
                _bild.enabled = an;
                if (an) Zeichnen(Camera.main, dt);
            }
            catch (Exception e) { _an = false; Fehler = e.Message; if (_bild != null) _bild.enabled = false; Plugin.Log.LogError("[o_weather] " + e); }
        }

        private static void Zeichnen(Camera cam, float dt)
        {
            Vector3 mitte = cam.transform.position;
            float k = Mathf.Clamp(1f / Mathf.Max(0.05f, PerfectPixelWithZoom.instance.getZoom()), 0.25f, 8f);   // k Welteinheiten = 64 Bildpunkte
            float rand = 3f * k, hh = cam.orthographicSize + rand, hw = cam.orthographicSize * cam.aspect + rand;
            float x0 = mitte.x - hw, y0 = mitte.y - hh, b = hw * 2f, h = hh * 2f;
            // Menge nach Bildfläche (Bezug 1920 x 1080), damit es auf großen Bildschirmen gleich dicht wirkt
            float flaeche = Mathf.Clamp(Screen.width * (float)Screen.height / (1920f * 1080f), 0.4f, 2f);
            int grund = Aktuell == "regen" ? 1000 : Aktuell == "schnee" ? 800 : 420;
            int n = Mathf.Clamp((int)(grund * flaeche * _staerke.Value / 50f), 10, Max);
            _go.transform.position = new Vector3(0f, 0f, Mathf.Clamp(0f, mitte.z + cam.nearClipPlane + 0.1f, mitte.z + cam.farClipPlane - 0.1f));
            for (int i = 0; i < n; i++)
            {
                float vx, vy, lx, ly, qx, qy, f = _f[i]; Color32 c;
                if (Aktuell == "regen")
                {
                    vx = 3f * k; vy = -20f * f * k;
                    float l = k / Mathf.Sqrt(vx * vx + vy * vy);
                    lx = vx * l * 0.45f * f; ly = vy * l * 0.45f * f;       // halbe Länge
                    qx = -vy * l * 0.035f; qy = vx * l * 0.035f;            // halbe Breite
                    c = new Color32(205, 218, 235, (byte)(120f * Blende));
                }
                else if (Aktuell == "schnee")
                {
                    vx = (0.5f + 0.9f * Mathf.Sin(_zeit * 0.9f + _ph[i])) * k; vy = -2.2f * f * k;
                    float r = 0.11f * (f - 0.3f) * k;
                    lx = 0f; ly = r; qx = r; qy = 0f;
                    c = new Color32(255, 255, 255, (byte)(225f * Blende));
                }
                else
                {
                    bool wolke = i % 8 == 0;
                    vx = (wolke ? 5f : 9f) * f * k; vy = (-0.5f + 0.8f * Mathf.Sin(_zeit * 1.3f + _ph[i])) * k;
                    float r = (wolke ? 2.4f * f : 0.07f) * k;
                    lx = 0f; ly = r * (wolke ? 0.5f : 0.6f); qx = r * (wolke ? 1f : 1.6f); qy = 0f;
                    c = wolke ? new Color32(214, 184, 130, (byte)(46f * Blende)) : new Color32(226, 198, 146, (byte)(150f * Blende));
                }
                // weiterbewegen und in den Ausschnitt zurückholen
                float x = x0 + Mathf.Repeat(_x[i] + vx * dt - x0, b), y = y0 + Mathf.Repeat(_y[i] + vy * dt - y0, h);
                _x[i] = x; _y[i] = y;
                int e = i * 4;
                _ecken[e] = new Vector3(x - qx - lx, y - qy - ly); _ecken[e + 1] = new Vector3(x - qx + lx, y - qy + ly);
                _ecken[e + 2] = new Vector3(x + qx + lx, y + qy + ly); _ecken[e + 3] = new Vector3(x + qx - lx, y + qy - ly);
                _farben[e] = _farben[e + 1] = _farben[e + 2] = _farben[e + 3] = c;
            }
            for (int e = n * 4; e < Max * 4; e++) _ecken[e] = new Vector3(x0, y0);      // ungenutzte Vierecke auf einen Punkt
            _mesh.vertices = _ecken;
            _mesh.colors32 = _farben;
            _mesh.bounds = new Bounds(new Vector3(mitte.x, mitte.y, 0f), new Vector3(b * 2f, h * 2f, 10f));
        }

        // Abnahmetest: Anteil der Bildpunkte (0..1), die sich im selben Bild mit/ohne Wetter unterscheiden; −1 = kein Wetter da
        internal static float SichtbarerAnteil()
        {
            if (!_an || _bild == null || !_bild.enabled || Camera.main == null) return -1f;
            var rt = new RenderTexture(960, 540, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            GameObject go = null; RenderTexture vorher = RenderTexture.active;
            try
            {
                rt.Create();
                var cam = Kartenfoto.EigeneKamera(rt, out go);
                cam.transform.position = Camera.main.transform.position;
                cam.orthographicSize = Camera.main.orthographicSize;
                var mit = Aufnahme(cam, rt, tex);
                _bild.enabled = false;
                var ohne = Aufnahme(cam, rt, tex);
                int n = 0;
                for (int i = 0; i < mit.Length; i++)
                    if (Math.Abs(mit[i].r - ohne[i].r) + Math.Abs(mit[i].g - ohne[i].g) + Math.Abs(mit[i].b - ohne[i].b) > 8) n++;
                return n / (float)mit.Length;
            }
            finally
            {
                _bild.enabled = true;
                RenderTexture.active = vorher;
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
                rt.Release(); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(tex);
            }
        }

        private static Color32[] Aufnahme(Camera cam, RenderTexture rt, Texture2D tex)
        {
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            return tex.GetPixels32();
        }
    }
}
