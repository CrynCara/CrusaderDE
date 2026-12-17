// o_smooth_zoom – Mausrad-Zoom zur Maus, mehr Zoom im Spiel, einstellbare Gleitdauer.
// Idee wie UCP3 „Smooth Zoom“ (Monsterfish/Krarilotus), eigene Umsetzung für DE (reines C#, Harmony):
//   - DE zoomt in PerfectPixelWithZoom (Stufen-Tabelle Zoom(): 0,125 … 1 … 4; im Spiel begrenzt adjustZoom auf zoomPos ≤ 3 = 1,0).
//   - Prefix auf adjustZoom: gleiche Regeln wie das Spiel, nur die Obergrenze im Spiel ist [Zoom] MaxStufe (3 = 100 %,
//     3,5 = 150 %, 4 = 200 %, 4,5 = 300 %, 5 = 400 %). Kommt der Aufruf vom Mausrad, wird „zur Maus“ für diesen Zoom gemerkt.
//   - Prefix/Postfix auf UpdateCameraScale: Weltpunkt unter der Maus vor und nach der Größenänderung; die Differenz
//     verschiebt die Kamera über CameraControls2D.setCameraPos (macht selbst die Randprüfung).
//   - [Zoom] Gleitdauer setzt smoovZoomDuration (Spiel: 0,2 s).
using System;
using HarmonyLib;
using BepInEx.Configuration;
using UnityEngine;
using CrusaderDE;

namespace UcpDE
{
    internal static class Zoom
    {
        private static ConfigEntry<float> _max, _gleit;
        private static ConfigEntry<bool> _zurMaus;
        private static bool _mausZoom;
        private static Vector3 _vorher;
        private static bool _hatVorher;

        private static readonly AccessTools.FieldRef<PerfectPixelWithZoom, float> ZoomPos = AccessTools.FieldRefAccess<PerfectPixelWithZoom, float>("zoomPos");
        private static readonly AccessTools.FieldRef<PerfectPixelWithZoom, float> Gleit = AccessTools.FieldRefAccess<PerfectPixelWithZoom, float>("smoovZoomDuration");
        private static readonly AccessTools.FieldRef<PerfectPixelWithZoom, Camera> Kamera = AccessTools.FieldRefAccess<PerfectPixelWithZoom, Camera>("cameraComponent");
        private static readonly AccessTools.FieldRef<PerfectPixelWithZoom, float> Interp = AccessTools.FieldRefAccess<PerfectPixelWithZoom, float>("zoomInterpolation");

        internal static void Starten(ConfigFile cfg)
        {
            _max = cfg.Bind("Zoom", "MaxLevel", 4f, "Largest zoom level in the game: 3 = 100 % (game), 3.5 = 150 %, 4 = 200 %, 4.5 = 300 %, 5 = 400 %.");
            _gleit = cfg.Bind("Zoom", "GlideSeconds", 0.2f, "Duration of the smooth zoom in seconds (game: 0.2).");
            _zurMaus = cfg.Bind("Zoom", "ToCursor", true, "Mouse wheel zoom keeps the point under the mouse pointer fixed.");
            var h = new Harmony("xcara.ucpde.zoom");
            h.Patch(AccessTools.Method(typeof(PerfectPixelWithZoom), nameof(PerfectPixelWithZoom.adjustZoom)), prefix: new HarmonyMethod(typeof(Zoom), nameof(AdjustPrefix)));
            h.Patch(AccessTools.Method(typeof(PerfectPixelWithZoom), nameof(PerfectPixelWithZoom.UpdateCameraScale)),
                prefix: new HarmonyMethod(typeof(Zoom), nameof(ScalePrefix)), postfix: new HarmonyMethod(typeof(Zoom), nameof(ScalePostfix)));
            Plugin.Log.LogInfo($"[o_smooth_zoom] active: MaxLevel {_max.Value}, glide duration {_gleit.Value} s, towards mouse {_zurMaus.Value}.");
        }

        // Spielregeln von adjustZoom, nur mit eigener Obergrenze im Spiel
        private static bool AdjustPrefix(PerfectPixelWithZoom __instance, float adjustment, bool loop)
        {
            try
            {
                if (GameData.Instance.game_type == 4) EngineInterface.TutorialAction(3);
                Gleit(__instance) = Mathf.Clamp(_gleit.Value, 0f, 2f);
                _mausZoom = _zurMaus.Value && Input.mouseScrollDelta.y != 0f;
                ref float pos = ref ZoomPos(__instance);
                pos += adjustment;
                if (CameraControls2D.instance.isMapLocked())
                {
                    float oben = Mathf.Clamp(_max.Value, 3f, 5f);
                    float unten = __instance.CanUserExtraZoom() ? 1f : 2f;
                    if (MainViewModel.Instance.IsMapEditorMode) unten -= 1f;
                    if (pos > oben) pos = loop ? unten : oben;
                    if (pos < unten) pos = loop ? oben : unten;
                }
                else pos = Mathf.Clamp(pos, 0f, 5f);
                AccessTools.Method(typeof(PerfectPixelWithZoom), "Zoom").Invoke(__instance, new object[] { pos });
                return false;
            }
            catch (Exception e) { Plugin.Log.LogError("[o_smooth_zoom] " + e.Message); return true; }
        }

        private static void ScalePrefix(PerfectPixelWithZoom __instance)
        {
            _hatVorher = false;
            if (!_mausZoom) return;
            Camera c = Kamera(__instance);
            if (c == null) return;
            _vorher = c.ScreenToWorldPoint(Input.mousePosition);
            _hatVorher = true;
        }

        private static void ScalePostfix(PerfectPixelWithZoom __instance)
        {
            if (!_hatVorher) return;
            try
            {
                Camera c = Kamera(__instance);
                Vector3 nachher = c.ScreenToWorldPoint(Input.mousePosition);
                Vector3 p = c.transform.position;
                CameraControls2D.instance?.setCameraPos(p.x + _vorher.x - nachher.x, p.y + _vorher.y - nachher.y);
                if (Interp(__instance) >= 1f) _mausZoom = false;
            }
            catch (Exception e) { Plugin.Log.LogError("[o_smooth_zoom] " + e.Message); _mausZoom = false; }
        }
    }
}
