using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace xCara.ResponsiveInputDE
{
    [BepInPlugin(Guid, "Responsive Input", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.responsiveinputde";
        internal static ManualLogSource Log;
        private static ConfigEntry<bool> _early;
        private static ConfigEntry<int> _queue;
        private static ConfigEntry<ReflexMode> _reflex;
        private static int _vanillaQueue = -1;

        private void Awake()
        {
            Log = Logger;
            const string s = "Responsive Input";
            _early = Config.Bind(s, "EarlyTick", true,
                "Start the next simulation step at the click instead of waiting for it; the step after it is left out, so the game speed stays the same. Single player only. / Der nächste Spieltakt startet beim Klick; der folgende entfällt dafür, das Spieltempo bleibt gleich. Nur Einzelspieler.");
            _queue = Config.Bind(s, "MaxQueuedFrames", 1,
                new ConfigDescription("Frames Unity may prepare ahead of the graphics card (Unity default 2, 0 = leave it). / So viele Bilder darf Unity vorbereiten (Standard 2, 0 = nicht ändern).", new AcceptableValueRange<int>(0, 3)));
            _reflex = Config.Bind(s, "NvidiaReflex", ReflexMode.On,
                "NVIDIA low latency mode for this game only; the driver settings stay untouched. Off, On or Boost (Boost keeps the card clock high). / NVIDIA-Modus für geringe Latenz, nur für dieses Spiel.");
            var wait = Config.Bind(s, "SameFrameMs", 8,
                new ConfigDescription("After a click the picture waits up to this many milliseconds for the result and draws it in the same frame. 0 = never. / Nach einem Klick wartet das Bild höchstens so lange auf das Ergebnis und zeigt es sofort. 0 = nie.", new AcceptableValueRange<int>(0, 15)));
            EarlyTick.WaitMs = wait.Value;
            wait.SettingChanged += (o, e) => EarlyTick.WaitMs = wait.Value;
            EarlyTick.Enabled = _early.Value;
            _early.SettingChanged += (o, e) => EarlyTick.Enabled = _early.Value;
            _queue.SettingChanged += (o, e) => ApplyQueue();
            _reflex.SettingChanged += (o, e) => Reflex.Set(_reflex.Value);
            try { EarlyTick.Install(new Harmony(Guid)); }
            catch (Exception e) { EarlyTick.Enabled = false; Log.LogError("EarlyTick not available: " + e.Message); }
        }

        // First frame with a working renderer; driven from EditorDirector.Update, which runs in every scene.
        private static bool _rendererReady;
        private static int _nextCheck;
        internal static void EveryFrame()
        {
            if (Time.frameCount < _nextCheck) return;
            _nextCheck = Time.frameCount + 120;
            ApplyQueue();
            if (_rendererReady || Time.frameCount < 60) return;
            _rendererReady = true;
            Reflex.Set(_reflex.Value);
            Log.LogInfo("Ready: EarlyTick=" + EarlyTick.Enabled + " maxQueuedFrames=" + QualitySettings.maxQueuedFrames + " (was " + _vanillaQueue + ") Reflex=" + Reflex.Status + ".");
        }

        private static void ApplyQueue()
        {
            if (_vanillaQueue < 0) _vanillaQueue = QualitySettings.maxQueuedFrames;
            int want = _queue.Value > 0 ? _queue.Value : _vanillaQueue;
            if (QualitySettings.maxQueuedFrames != want) QualitySettings.maxQueuedFrames = want;
        }

        private void OnDestroy() { }
    }
}
