using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace xCara.ResponsiveInputDE
{
    [BepInPlugin(Guid, "Responsive Input", "0.4.1")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "xcara.responsiveinputde";
        internal static ManualLogSource Log;
        private static ConfigEntry<bool> _early;
        private static ConfigEntry<int> _queue;
        private static ConfigEntry<ReflexMode> _reflex;
        private static int _vanillaQueue = -1;
        private static ConfigEntry<bool> _diag;
        private static float _nextDiag;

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
            var keys = Config.Bind(s, "Keys", true,
                "Also start the next step at once when a key is pressed (hotkeys, building shortcuts). / Auch bei einem Tastendruck sofort den nächsten Spieltakt starten (Kurztasten).");
            EarlyTick.Keys = keys.Value;
            keys.SettingChanged += (o, e) => EarlyTick.Keys = keys.Value;
            EarlyTick.Enabled = _early.Value;
            _early.SettingChanged += (o, e) => EarlyTick.Enabled = _early.Value;
            _queue.SettingChanged += (o, e) => ApplyQueue();
            _reflex.SettingChanged += (o, e) => Reflex.Set(_reflex.Value);
            var move = Config.Bind(s, "WaitAtFrameStart", true,
                "Move the frame rate wait (the minimap upload blocks until the previous picture is shown) from the middle of the frame to its start, so the frame works with the newest input right before it is shown. The minimap is one frame later. / Die Bildraten-Wartezeit (Minikarten-Upload wartet auf das Vorbild) aus der Bildmitte an den Bildanfang verlegen; das Bild arbeitet dann direkt vor dem Zeigen mit der neuesten Eingabe. Minikarte ein Bild später.");
            var early = Config.Bind(s, "ClickAtFrameStart", true,
                "Give a left click (select, place building) to the game at the start of the frame instead of after drawing; only when the mouse did not move and is not over the interface. / Linksklick (Auswahl, Gebäude setzen) schon am Bildanfang an das Spiel geben statt nach dem Zeichnen; nur wenn die Maus still steht und nicht über der Oberfläche ist.");
            var hook = Config.Bind(s, "ClickFromWindows", true,
                "Take the left click already when Windows reports it (low level mouse hook, mouse only, nothing is recorded), so the step runs while the frame still waits. Needs ClickAtFrameStart. Takes effect after a restart. / Den Linksklick schon übernehmen, wenn Windows ihn meldet (Low-Level-Maus-Hook, nur Maus, nichts wird aufgezeichnet); der Spieltakt läuft dann, während das Bild noch wartet. Braucht ClickAtFrameStart. Wirkt nach Neustart.");
            var guard = Config.Bind(s, "FreezeGuard", true,
                "Free picture buffers that an error while drawing left locked; without this the picture freezes after six such errors. / Bildpuffer freigeben, die ein Fehler beim Zeichnen gesperrt zurückgelassen hat; sonst friert das Bild nach sechs solchen Fehlern ein.");
            FrameStart.MoveWait = move.Value; move.SettingChanged += (o, e) => FrameStart.MoveWait = move.Value;
            FrameStart.EarlyClick = early.Value; early.SettingChanged += (o, e) => FrameStart.EarlyClick = early.Value;
            FrameStart.OsHook = hook.Value; hook.SettingChanged += (o, e) => FrameStart.OsHook = hook.Value;
            _diag = Config.Bind(s, "Diagnostics", false,
                "Write a short summary to the log every five minutes (early steps, same-frame redraws, early clicks, freed buffers). / Alle fünf Minuten eine kurze Zusammenfassung ins Log schreiben.");
            var h = new Harmony(Guid);
            if (guard.Value) { try { BufferGuard.Install(h); } catch (Exception e) { Log.LogError("FreezeGuard not available: " + e.Message); } }
            try { FrameStart.Install(h); }
            catch (Exception e) { FrameStart.MoveWait = false; FrameStart.EarlyClick = false; Log.LogError("WaitAtFrameStart/ClickAtFrameStart not available: " + e.Message); }
            try { EarlyTick.Install(h); }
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
            if (_diag.Value && _rendererReady && Time.realtimeSinceStartup >= _nextDiag)
            {
                if (_nextDiag > 0)
                    Log.LogInfo("Stats: early steps " + EarlyTick.Steps + ", same-frame redraws " + EarlyTick.Redraws + ", early clicks " + FrameStart.HandedOver +
                                " (from Windows " + FrameStart.FromHook + "), freed buffers " + BufferGuard.Freed + ", fps " + (1f / Time.smoothDeltaTime).ToString("F0") + ".");
                _nextDiag = Time.realtimeSinceStartup + 300f;
            }
            if (_rendererReady || Time.frameCount < 60) return;
            _rendererReady = true;
            Reflex.Set(_reflex.Value);
            WarnOthers();
            Log.LogInfo("Ready: EarlyTick=" + EarlyTick.Enabled + " WaitAtFrameStart=" + FrameStart.MoveWait + " ClickAtFrameStart=" + FrameStart.EarlyClick + " ClickFromWindows=" + FrameStart.OsHook + " maxQueuedFrames=" + QualitySettings.maxQueuedFrames + " (was " + _vanillaQueue + ") Reflex=" + Reflex.Status + ".");
        }

        // Other input-lag experiments patch the same places (frame start, duplicate click, borrowed steps, minimap upload). Running both
        // can swallow a click or double the borrowed step. Only a warning: they are private test plugins.
        private static void WarnOthers()
        {
            foreach (var other in new[] { "xcara.sofortakt", "xcara.klicksofortde" })
            {
                if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(other, out var pi) || pi.Instance is null) continue;
                bool on = true;
                foreach (var kv in pi.Instance.Config) if (kv.Key.Section == "Loesung" && kv.Key.Key == "Enabled" && kv.Value.BoxedValue is bool b) on = b;
                if (on) Log.LogWarning(pi.Metadata.Name + " is also active and patches the same places; switch one of them off ([Loesung] Enabled = false there).");
            }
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
